using InPlay.Data;
using InPlay.Models.Entities;

namespace InPlay.Services;

public class AttendanceRow
{
    public FacilityReservation Reservation { get; set; } = null!;
    public string Facility { get; set; } = "";
    public string BookedBy { get; set; } = "";
    public SportActivity? Activity { get; set; }
    /// <summary>Students who get restricted if this booking is marked as no-show (organizer + accepted participants).</summary>
    public List<int> AffectedUserIds { get; set; } = new();
}

public record RestrictedStudent(int UserId, string Name, string Email, DateOnly Until);

/// <summary>
/// Facility attendance / no-show handling (admin). Marking a booking as no-show restricts the person who booked it
/// and – for activity bookings – every accepted participant: no reservations, no creating or joining activities
/// for <see cref="PolicyService.RestrictionDays"/> days (rule enforced by <see cref="PolicyService"/>).
/// </summary>
public class AttendanceService
{
    private readonly AppDbContext _db;
    private readonly PolicyService _policy;
    private readonly RatingXpService _xp;
    private readonly NotificationService _notify;
    private readonly ActivityLogService _log;

    public AttendanceService(AppDbContext db, PolicyService policy, RatingXpService xp, NotificationService notify, ActivityLogService log)
    { _db = db; _policy = policy; _xp = xp; _notify = notify; _log = log; }

    private AttendanceRow ToRow(FacilityReservation r)
    {
        var activity = r.ActivityId == null ? null : _db.SportActivities.FirstOrDefault(a => a.ActivityId == r.ActivityId);
        var affected = new List<int> { r.UserId };
        if (activity != null)
            affected = _db.ParticipationRequests
                .Where(p => p.ActivityId == activity.ActivityId && p.RequestStatus == RequestStatus.Accepted)
                .Select(p => p.UserId)
                .AsEnumerable()   // SQL part ends here; Append runs in C# (EF cannot translate Append)
                .Append(r.UserId).Distinct().ToList();
        return new AttendanceRow
        {
            Reservation = r,
            Facility = _db.SportsFacilities.FirstOrDefault(f => f.FacilityId == r.FacilityId)?.FacilityName ?? "Removed facility",
            BookedBy = _db.Users.FirstOrDefault(u => u.UserId == r.UserId)?.FullName ?? "Student",
            Activity = activity,
            AffectedUserIds = affected
        };
    }

    // ================= Organizer: activity attendance =================
    public const int OrganizerAttendanceDays = 7;

    /// <summary>Organizer can take attendance from the start of the activity until 7 days after it.</summary>
    public static bool CanTakeAttendance(SportActivity a) =>
        a.Status != ActivityStatus.Cancelled && a.StartsAt <= DateTime.Now &&
        a.ActivityDate >= DateOnly.FromDateTime(DateTime.Today).AddDays(-OrganizerAttendanceDays);

    /// <summary>Accepted participants except the organizer, with their current mark.</summary>
    public List<ParticipationRequest> GetActivityAttendance(int activityId, int organizerId) =>
        _db.ParticipationRequests.Where(p => p.ActivityId == activityId && p.RequestStatus == RequestStatus.Accepted && p.UserId != organizerId)
            .OrderBy(p => p.ReviewedAt ?? p.RequestedAt).ToList();

    public ServiceResult SaveActivityAttendance(int organizerId, int activityId, Dictionary<int, bool> attended)
    {
        lock (_db.Sync)
        {
            var a = _db.SportActivities.FirstOrDefault(x => x.ActivityId == activityId);
            if (a == null || a.CreatorId != organizerId) return ServiceResult.Fail("Activity not found.");
            if (!CanTakeAttendance(a)) return ServiceResult.Fail($"Attendance can be taken from the start of the activity until {OrganizerAttendanceDays} days after it.");

            var rows = GetActivityAttendance(activityId, organizerId);
            if (rows.Any(r => !attended.ContainsKey(r.UserId))) return ServiceResult.Fail("Mark every participant as attended or not attended.");

            int absent = 0;
            var nowAbsent = new List<int>();
            var nowPresent = new List<int>();
            foreach (var r in rows)
            {
                bool value = attended[r.UserId];
                if (!value) absent++;
                if (r.Attended == value) continue;
                if (!value) nowAbsent.Add(r.UserId);
                else if (r.Attended == false) nowPresent.Add(r.UserId);
                r.Attended = value;
            }
            // absent → no XP for this activity
            foreach (var x in _db.XpRecords.Where(x => x.ActivityId == activityId && nowAbsent.Contains(x.UserId)
                         && (x.Reason == "Completed activity" || x.Reason == "First activity of the week")).ToList())
                _db.XpRecords.Remove(x);
            _db.SaveChanges();
            // corrected to "attended" → give back the XP (idempotent, skips absent people)
            if (nowPresent.Count > 0 && a.Status == ActivityStatus.Completed) _xp.AwardCompletionXp(a, notify: false);

            var until = a.ActivityDate.AddDays(_policy.RestrictionDays);
            foreach (var u in nowAbsent)
                _notify.CreateNotification(u, NotificationType.General,
                    $"{a.Title}: the organizer marked you as not attended. You can't make reservations, create or join activities until {until:dd MMM yyyy}.");
            foreach (var u in nowPresent)
                _notify.CreateNotification(u, NotificationType.General, $"{a.Title}: the organizer corrected your attendance to attended.");
            _log.Log(organizerId, "ActivityAttendanceSaved", activityId);
            return ServiceResult.Ok(absent == 0 ? "Everyone was marked as attended."
                : $"{absent} participant(s) marked as not attended – restricted until {until:dd MMM yyyy}.");
        }
    }

    // ================= Admin: facility bookings =================
    /// <summary>Bookings that have started and still need an attendance decision (last 14 days).</summary>
    public List<AttendanceRow> GetToReview()
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var since = today.AddDays(-14);
        return _db.FacilityReservations
            .Where(r => r.ReservationStatus == ReservationStatus.Confirmed && r.ReservationDate >= since && r.ReservationDate <= today)
            .OrderByDescending(r => r.ReservationDate).ThenByDescending(r => r.StartTime)
            .ToList()
            .Where(r => r.StartsAt <= now)
            .Select(ToRow).ToList();
    }

    /// <summary>How many days back the "Attended" tab shows (today included).</summary>
    public const int AttendedListDays = 7;

    /// <summary>Bookings marked as attended in the last 7 days – admin can still change them to "not attended".</summary>
    public List<AttendanceRow> GetAttendedRecent()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var since = today.AddDays(-(AttendedListDays - 1));
        return _db.FacilityReservations
            .Where(r => r.ReservationStatus == ReservationStatus.Attended && r.ReservationDate >= since && r.ReservationDate <= today)
            .OrderByDescending(r => r.ReservationDate).ThenByDescending(r => r.StartTime)
            .ToList()
            .Select(ToRow).ToList();
    }

    public List<AttendanceRow> GetNoShows()
    {
        var since = DateOnly.FromDateTime(DateTime.Today).AddDays(-60);
        return _db.FacilityReservations
            .Where(r => r.ReservationStatus == ReservationStatus.NoShow && r.ReservationDate >= since)
            .OrderByDescending(r => r.ReservationDate).ThenByDescending(r => r.StartTime)
            .ToList()
            .Select(ToRow).ToList();
    }

    public List<RestrictedStudent> GetRestrictedStudents() =>
        _db.Users.Where(u => u.Role == Roles.Student).ToList()
            .Select(u => (u, until: _policy.RestrictedUntil(u.UserId)))
            .Where(x => x.until != null)
            .Select(x => new RestrictedStudent(x.u.UserId, x.u.FullName, x.u.Email, x.until!.Value))
            .OrderBy(x => x.Until).ToList();

    public ServiceResult MarkAttended(int adminId, int reservationId)
    {
        lock (_db.Sync)
        {
            var r = _db.FacilityReservations.FirstOrDefault(x => x.ReservationId == reservationId);
            if (r == null || r.ReservationStatus != ReservationStatus.Confirmed) return ServiceResult.Fail("Booking not found or already reviewed.");
            if (r.StartsAt > DateTime.Now) return ServiceResult.Fail("This booking hasn't started yet.");
            r.ReservationStatus = ReservationStatus.Attended;
            _db.SaveChanges();
            _log.Log(adminId, "ReservationAttended", r.ReservationId);
            return ServiceResult.Ok("Marked as attended.");
        }
    }

    public ServiceResult MarkNoShow(int adminId, int reservationId)
    {
        lock (_db.Sync)
        {
            var r = _db.FacilityReservations.FirstOrDefault(x => x.ReservationId == reservationId);
            if (r == null || (r.ReservationStatus != ReservationStatus.Confirmed && r.ReservationStatus != ReservationStatus.Attended))
                return ServiceResult.Fail("Booking not found or already marked.");
            if (r.StartsAt > DateTime.Now) return ServiceResult.Fail("You can only mark a no-show after the booking has started.");

            var row = ToRow(r);
            r.ReservationStatus = ReservationStatus.NoShow;

            // nobody showed up → no completion XP for this activity
            if (row.Activity != null)
                foreach (var x in _db.XpRecords.Where(x => x.ActivityId == row.Activity.ActivityId && row.AffectedUserIds.Contains(x.UserId)
                             && (x.Reason == "Completed activity" || x.Reason == "Organized activity" || x.Reason == "First activity of the week")).ToList())
                    _db.XpRecords.Remove(x);
            _db.SaveChanges();

            var until = r.ReservationDate.AddDays(_policy.RestrictionDays);
            var what = row.Activity != null ? $"{row.Activity.Title} ({row.Facility})" : row.Facility;
            foreach (var u in row.AffectedUserIds)
                _notify.CreateNotification(u, NotificationType.General,
                    $"You were marked as not attended for {what} on {r.ReservationDate:dd MMM}. You can't make reservations, create or join activities until {until:dd MMM yyyy}.");
            _log.Log(adminId, "ReservationNoShow", r.ReservationId);
            return ServiceResult.Ok($"{row.AffectedUserIds.Count} student(s) restricted until {until:dd MMM yyyy}.");
        }
    }

    /// <summary>Corrects a mistaken no-show: booking becomes Attended, restriction and XP are restored.</summary>
    public ServiceResult UndoNoShow(int adminId, int reservationId)
    {
        lock (_db.Sync)
        {
            var r = _db.FacilityReservations.FirstOrDefault(x => x.ReservationId == reservationId);
            if (r == null || r.ReservationStatus != ReservationStatus.NoShow) return ServiceResult.Fail("No-show not found.");
            var row = ToRow(r);
            r.ReservationStatus = ReservationStatus.Attended;
            _db.SaveChanges();
            if (row.Activity?.Status == ActivityStatus.Completed) _xp.AwardCompletionXp(row.Activity, notify: false);
            foreach (var u in row.AffectedUserIds)
                _notify.CreateNotification(u, NotificationType.General,
                    $"The 'not attended' mark for {row.Facility} on {r.ReservationDate:dd MMM} was removed by the Sports Office.");
            _log.Log(adminId, "ReservationNoShowUndone", r.ReservationId);
            return ServiceResult.Ok("The booking is now marked as attended. Restrictions were lifted.");
        }
    }
}
