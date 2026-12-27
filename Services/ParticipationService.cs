using InPlay.Data;
using InPlay.Models.Entities;
using Microsoft.Extensions.Options;

namespace InPlay.Services;

public enum UserActivityState { None, Organizer, Pending, Accepted, Waiting }

/// <summary>No-show rule: a student who misses a reservation can't create or join activities for N days.</summary>
public class PolicyService
{
    private readonly AppDbContext _db;
    private readonly InPlayOptions _opt;
    public PolicyService(AppDbContext db, IOptions<InPlayOptions> opt) { _db = db; _opt = opt.Value; }

    public int RestrictionDays => _opt.NoShowRestrictionDays;

    /// <summary>
    /// A student is restricted for N days after a booking marked as no-show by the Sports Office when
    /// they made the booking, or they organized / were an accepted participant of the activity it was for.
    /// </summary>
    public DateOnly? RestrictedUntil(int userId)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var since = today.AddDays(-_opt.NoShowRestrictionDays);
        var myActivities = _db.ParticipationRequests
            .Where(p => p.UserId == userId && p.RequestStatus == RequestStatus.Accepted)
            .Select(p => p.ActivityId).ToHashSet();
        var lastFacilityNoShow = _db.FacilityReservations
            .Where(r => r.ReservationStatus == ReservationStatus.NoShow && r.ReservationDate >= since &&
                        (r.UserId == userId || (r.ActivityId != null && myActivities.Contains(r.ActivityId.Value))))
            .Select(r => (DateOnly?)r.ReservationDate).OrderByDescending(d => d).FirstOrDefault();
        // marked "Not attended" by the organizer of an activity
        var missedIds = _db.ParticipationRequests.Where(p => p.UserId == userId && p.Attended == false).Select(p => p.ActivityId).ToHashSet();
        var lastMissedActivity = _db.SportActivities
            .Where(a => missedIds.Contains(a.ActivityId) && a.ActivityDate >= since)
            .Select(a => (DateOnly?)a.ActivityDate).OrderByDescending(d => d).FirstOrDefault();
        var lastNoShow = new[] { lastFacilityNoShow, lastMissedActivity }.Max();
        if (lastNoShow == null) return null;
        var until = lastNoShow.Value.AddDays(_opt.NoShowRestrictionDays);
        return until >= today ? until : null;
    }

    public ServiceResult CheckNotRestricted(int userId)
    {
        var until = RestrictedUntil(userId);
        return until == null ? ServiceResult.Ok()
            : ServiceResult.Fail($"You missed an activity or a facility booking, so you can't make reservations, create or join activities until {until:dd MMM yyyy}.");
    }

    // ---------------- one thing at a time: no overlapping activities / bookings
    /// <summary>
    /// What the student is already committed to at this time (accepted or organized activity, personal facility booking), or null.
    /// Pending requests and waiting lists don't count. Back-to-back times (one ends when the other starts) are fine.
    /// </summary>
    public string? FindTimeConflict(int userId, DateOnly date, TimeOnly start, TimeOnly end, int? ignoreActivityId = null)
    {
        var mine = _db.ParticipationRequests.Where(p => p.UserId == userId && p.RequestStatus == RequestStatus.Accepted).Select(p => p.ActivityId).ToList();
        var a = _db.SportActivities.FirstOrDefault(x => mine.Contains(x.ActivityId) && x.ActivityId != ignoreActivityId &&
            x.Status == ActivityStatus.Open && x.ActivityDate == date && x.StartTime < end && start < x.EndTime);
        if (a != null) return $"{a.Title} ({a.StartTime:HH\\:mm}–{a.EndTime:HH\\:mm})";
        // bookings made for an activity are covered by the activity itself
        var r = _db.FacilityReservations.FirstOrDefault(x => x.UserId == userId && x.ActivityId == null &&
            x.ReservationStatus == ReservationStatus.Confirmed && x.ReservationDate == date && x.StartTime < end && start < x.EndTime);
        if (r == null) return null;
        var facility = _db.SportsFacilities.FirstOrDefault(f => f.FacilityId == r.FacilityId)?.FacilityName ?? "Facility";
        return $"{facility} booking ({r.StartTime:HH\\:mm}–{r.EndTime:HH\\:mm})";
    }

    /// <summary>
    /// The student is now committed to this time → closes their pending requests and waiting list entries
    /// for other activities that overlap with it, and tells them (caller holds the lock).
    /// </summary>
    public void CloseOverlappingRequests(int userId, DateOnly date, TimeOnly start, TimeOnly end, string because, int? exceptActivityId = null)
    {
        var requests = _db.ParticipationRequests.Where(r => r.UserId == userId && r.RequestStatus == RequestStatus.Pending).ToList();
        var waiting = _db.WaitingList.Where(w => w.UserId == userId && w.WaitingStatus == WaitingStatus.Waiting).ToList();
        var ids = requests.Select(r => r.ActivityId).Concat(waiting.Select(w => w.ActivityId)).Distinct().ToList();
        if (ids.Count == 0) return;
        var overlapping = _db.SportActivities.Where(a => ids.Contains(a.ActivityId) && a.ActivityId != exceptActivityId &&
            a.Status == ActivityStatus.Open && a.ActivityDate == date && a.StartTime < end && start < a.EndTime).ToList();
        if (overlapping.Count == 0) return;
        foreach (var a in overlapping)
        {
            foreach (var r in requests.Where(r => r.ActivityId == a.ActivityId)) { r.RequestStatus = RequestStatus.Cancelled; r.ReviewedAt = DateTime.UtcNow; }
            foreach (var w in waiting.Where(w => w.ActivityId == a.ActivityId)) w.WaitingStatus = WaitingStatus.Left;
            _db.Notifications.Add(new Notification
            {
                UserId = userId, NotificationType = NotificationType.General, Link = $"/Activities/Details/{a.ActivityId}",
                Message = $"Your request for {a.Title} was closed because it overlaps with {because}."
            });
        }
        _db.SaveChanges();
        // the people behind them on the waiting lists move up
        foreach (var a in overlapping)
        {
            int i = 1;
            foreach (var w in _db.WaitingList.Where(w => w.ActivityId == a.ActivityId && w.WaitingStatus == WaitingStatus.Waiting).OrderBy(w => w.Position).ToList()) w.Position = i++;
        }
        _db.SaveChanges();
    }
}

/// <summary>Participation & Waiting List Management Module (SDD 4.2)</summary>
public class ParticipationService
{
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;
    private readonly PolicyService _policy;
    private readonly ActivityLogService _log;

    public ParticipationService(AppDbContext db, NotificationService notify, PolicyService policy, ActivityLogService log)
    { _db = db; _notify = notify; _policy = policy; _log = log; }

    private SportActivity? Activity(int id) => _db.SportActivities.FirstOrDefault(a => a.ActivityId == id);
    private string UserName(int id) => _db.Users.FirstOrDefault(u => u.UserId == id)?.FullName ?? "A student";

    // ---------------- queries
    public int AcceptedCount(int activityId) =>
        _db.ParticipationRequests.Count(r => r.ActivityId == activityId && r.RequestStatus == RequestStatus.Accepted);

    public bool IsFull(SportActivity a) => AcceptedCount(a.ActivityId) >= a.Capacity;

    public List<ParticipationRequest> GetActivityParticipants(int activityId) =>
        _db.ParticipationRequests.Where(r => r.ActivityId == activityId && r.RequestStatus == RequestStatus.Accepted)
            .OrderBy(r => r.ReviewedAt ?? r.RequestedAt).ToList();

    public List<ParticipationRequest> GetParticipationRequests(int activityId) =>
        _db.ParticipationRequests.Where(r => r.ActivityId == activityId && r.RequestStatus == RequestStatus.Pending)
            .OrderBy(r => r.RequestedAt).ToList();

    public List<WaitingListEntry> GetWaitingList(int activityId) =>
        _db.WaitingList.Where(w => w.ActivityId == activityId && w.WaitingStatus == WaitingStatus.Waiting)
            .OrderBy(w => w.Position).ToList();

    public (UserActivityState state, int? position) CheckParticipationStatus(int userId, SportActivity a)
    {
        if (a.CreatorId == userId) return (UserActivityState.Organizer, null);
        var req = _db.ParticipationRequests.FirstOrDefault(r => r.ActivityId == a.ActivityId && r.UserId == userId &&
            (r.RequestStatus == RequestStatus.Pending || r.RequestStatus == RequestStatus.Accepted));
        if (req?.RequestStatus == RequestStatus.Accepted) return (UserActivityState.Accepted, null);
        if (req?.RequestStatus == RequestStatus.Pending) return (UserActivityState.Pending, null);
        var w = _db.WaitingList.FirstOrDefault(x => x.ActivityId == a.ActivityId && x.UserId == userId && x.WaitingStatus == WaitingStatus.Waiting);
        return w != null ? (UserActivityState.Waiting, w.Position) : (UserActivityState.None, null);
    }

    public int PendingRequestsForOrganizer(int organizerId)
    {
        var mine = _db.SportActivities.Where(a => a.CreatorId == organizerId && a.Status == ActivityStatus.Open).Select(a => a.ActivityId).ToHashSet();
        return _db.ParticipationRequests.Count(r => mine.Contains(r.ActivityId) && r.RequestStatus == RequestStatus.Pending);
    }

    // ---------------- commands
    public ServiceResult SendParticipationRequest(int userId, int activityId)
    {
        var restriction = _policy.CheckNotRestricted(userId);
        if (!restriction.Succeeded) return restriction;
        lock (_db.Sync)
        {
            var a = Activity(activityId);
            if (a == null || a.Status != ActivityStatus.Open || a.StartsAt <= DateTime.Now)
                return ServiceResult.Fail("This activity is no longer available.");
            var (state, _) = CheckParticipationStatus(userId, a);
            if (state != UserActivityState.None) return ServiceResult.Fail("You already have a request for this activity.");
            if (_policy.FindTimeConflict(userId, a.ActivityDate, a.StartTime, a.EndTime, a.ActivityId) is string busy)
                return ServiceResult.Fail($"You already have {busy} at this time.");
            if (IsFull(a)) return JoinWaitingListInternal(userId, a);

            _db.ParticipationRequests.Add(new ParticipationRequest { ActivityId = a.ActivityId, UserId = userId });
            _db.SaveChanges();
            _notify.CreateNotification(a.CreatorId, NotificationType.JoinRequest,
                $"{UserName(userId)} wants to join {a.Title}", $"/MyActivities?tab=organizing&activityId={a.ActivityId}");
            _log.Log(userId, "ParticipationRequested", a.ActivityId);
            return ServiceResult.Ok("Request sent. The organizer will review it.");
        }
    }

    public ServiceResult CancelRequest(int userId, int activityId)
    {
        lock (_db.Sync)
        {
            var req = _db.ParticipationRequests.FirstOrDefault(r => r.ActivityId == activityId && r.UserId == userId && r.RequestStatus == RequestStatus.Pending);
            if (req == null) return ServiceResult.Fail("No pending request found.");
            req.RequestStatus = RequestStatus.Cancelled;
            req.ReviewedAt = DateTime.UtcNow;
            _db.SaveChanges();
            return ServiceResult.Ok("Request cancelled.");
        }
    }

    public ServiceResult ApproveParticipationRequest(int organizerId, int requestId)
    {
        lock (_db.Sync)
        {
            var req = _db.ParticipationRequests.FirstOrDefault(r => r.RequestId == requestId);
            var a = req == null ? null : Activity(req.ActivityId);
            if (req == null || a == null || a.CreatorId != organizerId) return ServiceResult.Fail("Request not found.");
            if (req.RequestStatus != RequestStatus.Pending) return ServiceResult.Fail("This request has already been processed.");
            if (a.Status != ActivityStatus.Open || a.StartsAt <= DateTime.Now) return ServiceResult.Fail("This activity is no longer open.");
            if (_policy.RestrictedUntil(req.UserId) != null) return ServiceResult.Fail($"{UserName(req.UserId)} is restricted because of a no-show and can't join right now.");
            if (_policy.FindTimeConflict(req.UserId, a.ActivityDate, a.StartTime, a.EndTime, a.ActivityId) != null)
                return ServiceResult.Fail($"{UserName(req.UserId)} already has something else at this time and can't be accepted.");

            req.ReviewedAt = DateTime.UtcNow;
            if (IsFull(a))
            {
                // capacity reached → move the student to the waiting list (SDD 3.6)
                req.RequestStatus = RequestStatus.Cancelled;
                _db.SaveChanges();
                JoinWaitingListInternal(req.UserId, a);
                return ServiceResult.Fail($"{a.Title} is full, so {UserName(req.UserId)} was added to the waiting list.");
            }
            req.RequestStatus = RequestStatus.Accepted;
            _db.SaveChanges();
            _notify.CreateNotification(req.UserId, NotificationType.RequestAccepted,
                $"Your request to join {a.Title} was accepted", $"/Activities/Details/{a.ActivityId}");
            _policy.CloseOverlappingRequests(req.UserId, a.ActivityDate, a.StartTime, a.EndTime, a.Title, a.ActivityId);
            _log.Log(organizerId, "ParticipationAccepted", req.RequestId);
            return ServiceResult.Ok($"{UserName(req.UserId)} was added to {a.Title}.");
        }
    }

    public ServiceResult RejectParticipationRequest(int organizerId, int requestId)
    {
        lock (_db.Sync)
        {
            var req = _db.ParticipationRequests.FirstOrDefault(r => r.RequestId == requestId);
            var a = req == null ? null : Activity(req.ActivityId);
            if (req == null || a == null || a.CreatorId != organizerId) return ServiceResult.Fail("Request not found.");
            if (req.RequestStatus != RequestStatus.Pending) return ServiceResult.Fail("This request has already been processed.");
            req.RequestStatus = RequestStatus.Rejected;
            req.ReviewedAt = DateTime.UtcNow;
            _db.SaveChanges();
            _notify.CreateNotification(req.UserId, NotificationType.RequestRejected,
                $"Your request to join {a.Title} was declined", "/Activities");
            _log.Log(organizerId, "ParticipationRejected", req.RequestId);
            return ServiceResult.Ok("Request rejected.");
        }
    }

    public ServiceResult AcceptAll(int organizerId, int activityId)
    {
        var ids = GetParticipationRequests(activityId).Select(r => r.RequestId).ToList();
        if (ids.Count == 0) return ServiceResult.Fail("There are no pending requests.");
        int accepted = 0;
        foreach (var id in ids) if (ApproveParticipationRequest(organizerId, id).Succeeded) accepted++;
        return accepted == ids.Count ? ServiceResult.Ok($"{accepted} requests accepted.")
            : ServiceResult.Ok($"{accepted} accepted · {ids.Count - accepted} not accepted (activity full → waiting list, student restricted or busy at this time).");
    }

    public ServiceResult LeaveActivity(int userId, int activityId)
    {
        lock (_db.Sync)
        {
            var a = Activity(activityId);
            var req = _db.ParticipationRequests.FirstOrDefault(r => r.ActivityId == activityId && r.UserId == userId && r.RequestStatus == RequestStatus.Accepted);
            if (a == null || req == null) return ServiceResult.Fail("You are not a participant of this activity.");
            if (a.CreatorId == userId) return ServiceResult.Fail("Organizers can't leave their own activity. Cancel it instead.");
            if (!ParticipationRules.CanRemoveParticipants(a.StartsAt))
                return ServiceResult.Fail($"You can't leave an activity less than {ParticipationRules.RemoveLockHours} hours before it starts.");
            req.RequestStatus = RequestStatus.Left;
            req.ReviewedAt = DateTime.UtcNow;
            _db.SaveChanges();
            _notify.CreateNotification(a.CreatorId, NotificationType.ParticipantLeft, $"{UserName(userId)} left {a.Title}", $"/MyActivities?tab=organizing&activityId={a.ActivityId}");
            _log.Log(userId, "ParticipationLeft", a.ActivityId);
            UpdateWaitingList(a);
            return ServiceResult.Ok($"You left {a.Title}.");
        }
    }

    public ServiceResult RemoveParticipant(int organizerId, int activityId, int userId)
    {
        lock (_db.Sync)
        {
            var a = Activity(activityId);
            if (a == null || a.CreatorId != organizerId) return ServiceResult.Fail("Activity not found.");
            if (userId == organizerId) return ServiceResult.Fail("You can't remove yourself.");
            if (!ParticipationRules.CanRemoveParticipants(a.StartsAt))
                return ServiceResult.Fail($"Participants can't be removed less than {ParticipationRules.RemoveLockHours} hours before the activity starts.");
            var req = _db.ParticipationRequests.FirstOrDefault(r => r.ActivityId == activityId && r.UserId == userId && r.RequestStatus == RequestStatus.Accepted);
            if (req == null) return ServiceResult.Fail("Participant not found.");
            req.RequestStatus = RequestStatus.Removed;
            req.ReviewedAt = DateTime.UtcNow;
            _db.SaveChanges();
            _notify.CreateNotification(userId, NotificationType.ActivityUpdated, $"You were removed from {a.Title} by the organizer", "/Activities");
            _log.Log(organizerId, "ParticipantRemoved", req.RequestId);
            UpdateWaitingList(a);
            return ServiceResult.Ok($"{UserName(userId)} was removed.");
        }
    }

    public ServiceResult JoinWaitingList(int userId, int activityId)
    {
        var restriction = _policy.CheckNotRestricted(userId);
        if (!restriction.Succeeded) return restriction;
        lock (_db.Sync)
        {
            var a = Activity(activityId);
            if (a == null || a.Status != ActivityStatus.Open || a.StartsAt <= DateTime.Now) return ServiceResult.Fail("This activity is no longer available.");
            if (CheckParticipationStatus(userId, a).state != UserActivityState.None) return ServiceResult.Fail("You already have a request for this activity.");
            if (_policy.FindTimeConflict(userId, a.ActivityDate, a.StartTime, a.EndTime, a.ActivityId) is string busy)
                return ServiceResult.Fail($"You already have {busy} at this time.");
            if (!IsFull(a)) return SendParticipationRequest(userId, activityId);
            return JoinWaitingListInternal(userId, a);
        }
    }

    private ServiceResult JoinWaitingListInternal(int userId, SportActivity a)
    {
        if (_db.WaitingList.Any(w => w.ActivityId == a.ActivityId && w.UserId == userId && w.WaitingStatus == WaitingStatus.Waiting))
            return ServiceResult.Fail("You are already on the waiting list.");
        int pos = GetWaitingList(a.ActivityId).Select(w => w.Position).DefaultIfEmpty(0).Max() + 1;
        _db.WaitingList.Add(new WaitingListEntry { ActivityId = a.ActivityId, UserId = userId, Position = pos });
        _db.SaveChanges();
        _log.Log(userId, "WaitingListJoined", a.ActivityId);
        return ServiceResult.Ok($"You're #{pos} on the waiting list for {a.Title}.");
    }

    public ServiceResult LeaveWaitingList(int userId, int activityId)
    {
        lock (_db.Sync)
        {
            var w = _db.WaitingList.FirstOrDefault(x => x.ActivityId == activityId && x.UserId == userId && x.WaitingStatus == WaitingStatus.Waiting);
            if (w == null) return ServiceResult.Fail("You are not on this waiting list.");
            w.WaitingStatus = WaitingStatus.Left;
            _db.SaveChanges();
            Renumber(activityId);
            _db.SaveChanges();
            return ServiceResult.Ok("You left the waiting list.");
        }
    }

    /// <summary>Moves people from the waiting list into free spots (caller holds the lock).</summary>
    public void UpdateWaitingList(SportActivity a)
    {
        while (a.Status == ActivityStatus.Open && !IsFull(a))
        {
            var next = GetWaitingList(a.ActivityId).FirstOrDefault();
            if (next == null) break;
            if (_policy.RestrictedUntil(next.UserId) != null)
            {
                // restricted after a no-show → can't take the spot
                next.WaitingStatus = WaitingStatus.Left;
                _notify.CreateNotification(next.UserId, NotificationType.General,
                    $"A spot opened in {a.Title}, but you can't join activities right now because of a no-show.", "/Activities");
                continue;
            }
            if (_policy.FindTimeConflict(next.UserId, a.ActivityDate, a.StartTime, a.EndTime, a.ActivityId) is string busy)
            {
                // e.g. the activity was moved to a time when the student already has something else
                next.WaitingStatus = WaitingStatus.Left;
                _notify.CreateNotification(next.UserId, NotificationType.General,
                    $"A spot opened in {a.Title}, but you already have {busy} at this time.", $"/Activities/Details/{a.ActivityId}");
                continue;
            }
            next.WaitingStatus = WaitingStatus.Confirmed;
            _db.ParticipationRequests.Add(new ParticipationRequest
            {
                ActivityId = a.ActivityId, UserId = next.UserId, RequestStatus = RequestStatus.Accepted,
                RequestedAt = next.JoinedAt, ReviewedAt = DateTime.UtcNow
            });
            _db.SaveChanges();
            _notify.CreateNotification(next.UserId, NotificationType.WaitingListPromoted,
                $"A spot opened up — you're now in {a.Title}!", $"/Activities/Details/{a.ActivityId}");
            _policy.CloseOverlappingRequests(next.UserId, a.ActivityDate, a.StartTime, a.EndTime, a.Title, a.ActivityId);
            _log.Log(next.UserId, "WaitingListPromoted", a.ActivityId);
        }
        Renumber(a.ActivityId);
        _db.SaveChanges();
    }

    private void Renumber(int activityId)
    {
        int i = 1;
        foreach (var w in GetWaitingList(activityId)) w.Position = i++;
    }

    /// <summary>Creates the organizer's own accepted participation (caller holds the lock).</summary>
    public void AddOrganizerAsParticipant(SportActivity a)
    {
        _db.ParticipationRequests.Add(new ParticipationRequest
        {
            ActivityId = a.ActivityId, UserId = a.CreatorId, RequestStatus = RequestStatus.Accepted, ReviewedAt = DateTime.UtcNow
        });
        _db.SaveChanges();
    }
}
