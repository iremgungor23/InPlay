using InPlay.Data;
using InPlay.Models.Entities;

namespace InPlay.Services;

public enum SlotState { Available, AlmostFull, Full, Booked, Training, Yours, Past, Closed }

public record SlotCell(DateOnly Date, TimeOnly Start, TimeOnly End, SlotState State, int? Left, string? Label);

public class WeekGrid
{
    public SportsFacility Facility { get; init; } = null!;
    public DateOnly WeekStart { get; init; }
    public List<DateOnly> Days { get; init; } = new();
    public List<TimeOnly> Times { get; init; } = new();
    public Dictionary<(DateOnly, TimeOnly), SlotCell> Cells { get; init; } = new();
}

public record AdminBooking(FacilityReservation Reservation, string UserName, string Email, string? ActivityTitle, int? ActivityCapacity, int? Participants);

/// <summary>Facility Reservation Management Module (SDD 4.2)</summary>
public class ReservationService
{
    private readonly AppDbContext _db;
    private readonly ActivityLogService _log;
    private readonly NotificationService _notify;

    private readonly PolicyService _policy;

    public ReservationService(AppDbContext db, ActivityLogService log, NotificationService notify, PolicyService policy)
    { _db = db; _log = log; _notify = notify; _policy = policy; }

    public static DateOnly WeekStartOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public List<SportsFacility> GetSportsFacilities() => _db.SportsFacilities.OrderBy(f => f.FacilityId).ToList();
    public SportsFacility? GetFacility(int id) => _db.SportsFacilities.FirstOrDefault(f => f.FacilityId == id);

    private List<FacilityReservation> ConfirmedOverlapping(int facilityId, DateOnly date, TimeOnly start, TimeOnly end) =>
        _db.FacilityReservations.Where(r => r.FacilityId == facilityId && r.ReservationDate == date &&
            r.ReservationStatus == ReservationStatus.Confirmed && r.StartTime < end && start < r.EndTime).ToList();

    public ClubTrainingSchedule? TrainingAt(int facilityId, DateOnly date, TimeOnly start, TimeOnly end)
    {
        var dow = date.DayOfWeek;
        return _db.ClubTrainingSchedules.FirstOrDefault(t => t.FacilityId == facilityId && t.DayOfWeek == dow &&
            t.EffectiveStartDate <= date && date <= t.EffectiveEndDate && t.StartTime < end && start < t.EndTime);
    }

    public string ClubName(int clubId) => _db.Clubs.FirstOrDefault(c => c.ClubId == clubId)?.DisplayName ?? "Club";

    // ---------------- availability grid
    public WeekGrid GetFacilityAvailability(int facilityId, DateOnly weekStart, int userId)
    {
        var f = GetFacility(facilityId) ?? throw new ArgumentException("Facility not found");
        weekStart = WeekStartOf(weekStart);
        var grid = new WeekGrid { Facility = f, WeekStart = weekStart };
        for (int i = 0; i < 7; i++) grid.Days.Add(weekStart.AddDays(i));
        int open = f.OpenTime.Hour * 60 + f.OpenTime.Minute, close = f.CloseTime.Hour * 60 + f.CloseTime.Minute;
        for (int m = open; m + f.SlotMinutes <= close && f.SlotMinutes > 0; m += f.SlotMinutes)
            grid.Times.Add(new TimeOnly(m / 60, m % 60));

        // load the whole week once (2 queries) instead of querying every cell
        var weekEnd = weekStart.AddDays(6);
        var weekReservations = _db.FacilityReservations.Where(r => r.FacilityId == f.FacilityId && r.ReservationStatus == ReservationStatus.Confirmed &&
            r.ReservationDate >= weekStart && r.ReservationDate <= weekEnd).ToList();
        var trainings = _db.ClubTrainingSchedules.Where(t => t.FacilityId == f.FacilityId &&
            t.EffectiveStartDate <= weekEnd && t.EffectiveEndDate >= weekStart).ToList();
        var clubNames = _db.Clubs.ToList().ToDictionary(c => c.ClubId, c => c.DisplayName); // DisplayName is computed in C#

        var now = DateTime.Now;
        foreach (var d in grid.Days)
        foreach (var t in grid.Times)
        {
            var end = t.AddMinutes(f.SlotMinutes);
            var overlapping = weekReservations.Where(r => r.ReservationDate == d && r.StartTime < end && t < r.EndTime).ToList();
            bool mine = overlapping.Any(r => r.UserId == userId);
            var training = trainings.FirstOrDefault(x => x.AppliesTo(d) && x.StartTime < end && t < x.EndTime);
            SlotState state; int? left = null; string? label = null;

            if (f.AvailabilityStatus == FacilityStatus.Maintenance || !f.IsOpenOn(d.DayOfWeek)) state = SlotState.Closed; // maintenance or closed day
            else if (mine) { state = SlotState.Yours; if (f.IsShared) left = f.Capacity - overlapping.Count; }
            else if (training != null) { state = SlotState.Training; label = clubNames.GetValueOrDefault(training.ClubId, "Club"); }
            else if (d.ToDateTime(t) <= now) state = SlotState.Past;
            else if (f.IsShared)
            {
                left = f.Capacity - overlapping.Count;
                state = left <= 0 ? SlotState.Full : left <= 3 ? SlotState.AlmostFull : SlotState.Available;
            }
            else state = overlapping.Count > 0 ? SlotState.Booked : SlotState.Available;

            grid.Cells[(d, t)] = new SlotCell(d, t, end, state, left, label);
        }
        return grid;
    }

    // ---------- Admin · reservation calendar (read-only)
    /// <summary>All non-cancelled bookings of a facility in the given week (past ones included).</summary>
    public List<FacilityReservation> GetWeekBookings(int facilityId, DateOnly weekStart)
    {
        weekStart = WeekStartOf(weekStart);
        var weekEnd = weekStart.AddDays(6);
        return _db.FacilityReservations.Where(r => r.FacilityId == facilityId && r.ReservationStatus != ReservationStatus.Cancelled &&
            r.ReservationDate >= weekStart && r.ReservationDate <= weekEnd).ToList();
    }

    /// <summary>Who booked + linked activity info, for the admin slot detail panel.</summary>
    public List<AdminBooking> DescribeBookings(IEnumerable<FacilityReservation> bookings)
    {
        var list = bookings.ToList();
        var userIds = list.Select(r => r.UserId).Distinct().ToList();
        var users = _db.Users.Where(u => userIds.Contains(u.UserId)).ToDictionary(u => u.UserId);
        var actIds = list.Where(r => r.ActivityId != null).Select(r => r.ActivityId!.Value).Distinct().ToList();
        var acts = _db.SportActivities.Where(a => actIds.Contains(a.ActivityId)).ToDictionary(a => a.ActivityId);
        var accepted = _db.ParticipationRequests.Where(p => actIds.Contains(p.ActivityId) && p.RequestStatus == RequestStatus.Accepted)
            .GroupBy(p => p.ActivityId).Select(g => new { g.Key, Count = g.Count() }).ToDictionary(x => x.Key, x => x.Count);
        return list.OrderBy(r => r.CreatedAt).Select(r =>
        {
            users.TryGetValue(r.UserId, out var u);
            SportActivity? a = r.ActivityId != null && acts.TryGetValue(r.ActivityId.Value, out var x) ? x : null;
            return new AdminBooking(r, u?.FullName ?? "Deleted user", u?.Email ?? "", a?.Title, a?.Capacity,
                a == null ? null : accepted.GetValueOrDefault(a.ActivityId));
        }).ToList();
    }

    public ServiceResult CheckReservationConflict(SportsFacility f, DateOnly date, TimeOnly start, int userId)
    {
        var end = start.AddMinutes(f.SlotMinutes);
        if (f.AvailabilityStatus == FacilityStatus.Maintenance) return ServiceResult.Fail($"{f.FacilityName} is under maintenance.");
        if (!f.IsOpenOn(date.DayOfWeek)) return ServiceResult.Fail($"{f.FacilityName} is closed on {date.DayOfWeek}s.");
        if (start < f.OpenTime || end > f.CloseTime || end <= start) return ServiceResult.Fail("Please choose a time within opening hours.");
        if (((start.Hour * 60 + start.Minute) - (f.OpenTime.Hour * 60 + f.OpenTime.Minute)) % f.SlotMinutes != 0)
            return ServiceResult.Fail("Please choose one of the listed time slots.");
        if (date.ToDateTime(start) <= DateTime.Now) return ServiceResult.Fail("You can't book a time in the past.");
        if (date > DateOnly.FromDateTime(DateTime.Today).AddDays(28)) return ServiceResult.Fail("You can book up to 4 weeks in advance.");
        var training = TrainingAt(f.FacilityId, date, start, end);
        if (training != null) return ServiceResult.Fail($"This slot is reserved for {ClubName(training.ClubId)} training.");
        var overlapping = ConfirmedOverlapping(f.FacilityId, date, start, end).ToList();
        if (overlapping.Any(r => r.UserId == userId)) return ServiceResult.Fail("You already have a booking for this slot.");
        if (!f.IsShared && overlapping.Count > 0) return ServiceResult.Fail("Sorry, this slot was just booked by someone else.");
        if (f.IsShared && overlapping.Count >= f.Capacity) return ServiceResult.Fail("This slot is full.");
        return ServiceResult.Ok();
    }

    public ServiceResult CreateReservation(int userId, int facilityId, DateOnly date, TimeOnly start)
    {
        var restriction = _policy.CheckNotRestricted(userId);
        if (!restriction.Succeeded) return restriction;
        // The lock + re-check plays the role of a DB transaction / unique constraint (SDD 3.6 concurrency).
        lock (_db.Sync)
        {
            var f = GetFacility(facilityId);
            if (f == null) return ServiceResult.Fail("Facility not found.");
            var check = CheckReservationConflict(f, date, start, userId);
            if (!check.Succeeded) return check;
            var end = start.AddMinutes(f.SlotMinutes);
            if (_policy.FindTimeConflict(userId, date, start, end) is string busy) return ServiceResult.Fail($"You already have {busy} at this time.");
            var r = new FacilityReservation { FacilityId = f.FacilityId, UserId = userId, ReservationDate = date, StartTime = start, EndTime = start.AddMinutes(f.SlotMinutes) };
            _db.FacilityReservations.Add(r);
            _db.SaveChanges();
            _log.Log(userId, "ReservationCreated", r.ReservationId);
            _policy.CloseOverlappingRequests(userId, date, start, end, $"your {f.FacilityName} booking");
            return ServiceResult.Ok($"{f.FacilityName} · {date:ddd d MMM} · {start:HH\\:mm}–{r.EndTime:HH\\:mm}", r.ReservationId);
        }
    }

    public ServiceResult CancelReservation(int userId, int reservationId)
    {
        lock (_db.Sync)
        {
            var r = _db.FacilityReservations.FirstOrDefault(x => x.ReservationId == reservationId);
            if (r == null || r.UserId != userId) return ServiceResult.Fail("Reservation not found.");
            if (r.ReservationStatus != ReservationStatus.Confirmed) return ServiceResult.Fail("This reservation can't be cancelled.");
            if (r.ActivityId != null) return ServiceResult.Fail("This booking belongs to an activity. Edit or cancel the activity instead.");
            if (r.StartsAt <= DateTime.Now) return ServiceResult.Fail("Past reservations can't be cancelled.");
            r.ReservationStatus = ReservationStatus.Cancelled;
            _db.SaveChanges();
            _log.Log(userId, "ReservationCancelled", r.ReservationId);
            return ServiceResult.Ok("Reservation cancelled.");
        }
    }

    public List<FacilityReservation> GetUserReservations(int userId) =>
        _db.FacilityReservations.Where(r => r.UserId == userId).OrderBy(r => r.ReservationDate).ThenBy(r => r.StartTime).ToList();

    public FacilityReservation? GetReservationDetails(int id) => _db.FacilityReservations.FirstOrDefault(r => r.ReservationId == id);

    public int CountInSlot(int facilityId, DateOnly date, TimeOnly start)
    {
        var f = GetFacility(facilityId);
        return f == null ? 0 : ConfirmedOverlapping(facilityId, date, start, start.AddMinutes(f.SlotMinutes)).Count();
    }

    public int ReservationsThisWeek()
    {
        var ws = WeekStartOf(DateOnly.FromDateTime(DateTime.Today));
        return _db.FacilityReservations.Count(r => r.ReservationStatus != ReservationStatus.Cancelled && r.ReservationDate >= ws && r.ReservationDate < ws.AddDays(7));
    }

    /// <summary>Checks whether a campus facility is free for an activity (used by the Create Activity form).</summary>
    public ServiceResult CheckFacilityForActivity(int facilityId, DateOnly date, TimeOnly start, TimeOnly end, int? ignoreActivityId = null)
    {
        var f = GetFacility(facilityId);
        if (f == null) return ServiceResult.Fail("Facility not found.");
        if (date > DateOnly.FromDateTime(DateTime.Today).AddDays(28)) return ServiceResult.Fail("You can book up to 4 weeks in advance.");
        if (f.AvailabilityStatus == FacilityStatus.Maintenance) return ServiceResult.Fail($"{f.FacilityName} is under maintenance.");
        if (!f.IsOpenOn(date.DayOfWeek)) return ServiceResult.Fail($"{f.FacilityName} is closed on {date.DayOfWeek}s (open {f.OpenDaysLabel}).");
        if (start < f.OpenTime || end > f.CloseTime) return ServiceResult.Fail($"{f.FacilityName} is open {f.OpenTime:HH\\:mm}–{f.CloseTime:HH\\:mm}.");
        var training = TrainingAt(f.FacilityId, date, start, end);
        if (training != null) return ServiceResult.Fail($"Club training ({ClubName(training.ClubId)}) at this time.");
        if (!f.IsShared && ConfirmedOverlapping(f.FacilityId, date, start, end).Any(r => ignoreActivityId == null || r.ActivityId != ignoreActivityId))
            return ServiceResult.Fail("The facility is booked at this time.");
        return ServiceResult.Ok(f.IsShared ? "Available at this time" : "Available · the facility will be reserved for your activity");
    }

    /// <summary>
    /// Keeps the facility booking of an activity in sync (caller holds the lock):
    /// open on-campus activity at an exclusive facility → one Confirmed reservation covering its time;
    /// otherwise (off campus, shared facility, cancelled) → the booking is cancelled.
    /// </summary>
    public void SyncActivityReservation(SportActivity a)
    {
        var existing = _db.FacilityReservations.FirstOrDefault(r => r.ActivityId == a.ActivityId && r.ReservationStatus == ReservationStatus.Confirmed);
        var f = a.FacilityId == null ? null : GetFacility(a.FacilityId.Value);
        bool needed = a.Status == ActivityStatus.Open && !a.IsOffCampus && f != null && !f.IsShared;

        if (!needed)
        {
            if (existing != null) existing.ReservationStatus = ReservationStatus.Cancelled;
        }
        else if (existing == null)
        {
            _db.FacilityReservations.Add(new FacilityReservation
            {
                FacilityId = f!.FacilityId, UserId = a.CreatorId, ActivityId = a.ActivityId,
                ReservationDate = a.ActivityDate, StartTime = a.StartTime, EndTime = a.EndTime
            });
        }
        else
        {
            if (existing.ReservationDate != a.ActivityDate || existing.StartTime != a.StartTime)
                existing.ReminderSentAt = null;   // new time → remind again
            existing.FacilityId = f!.FacilityId;
            existing.ReservationDate = a.ActivityDate;
            existing.StartTime = a.StartTime;
            existing.EndTime = a.EndTime;
        }
        _db.SaveChanges();
        _log.Log(a.CreatorId, "ActivityReservationSynced", a.ActivityId);
    }
}
