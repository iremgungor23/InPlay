using InPlay.Data;
using InPlay.Models.Entities;

namespace InPlay.Services;

/// <summary>Club Training and Facility Management Module (SDD 4.2) – administrator operations.</summary>
public class FacilityTrainingService
{
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;
    private readonly ActivityLogService _log;

    public FacilityTrainingService(AppDbContext db, NotificationService notify, ActivityLogService log)
    { _db = db; _notify = notify; _log = log; }

    /// <summary>Clubs for dropdowns: active ones only, plus <paramref name="alsoInclude"/> (the club a training already belongs to).</summary>
    public List<Club> GetClubs(int? alsoInclude = null) =>
        _db.Clubs.Where(c => c.IsActive || c.ClubId == alsoInclude).OrderBy(c => c.ClubName).ThenBy(c => c.Category).ToList();
    public SportsFacility? GetFacilityInformation(int id) => _db.SportsFacilities.FirstOrDefault(f => f.FacilityId == id);

    // ---------------- facilities
    public ServiceResult SaveFacility(int adminId, SportsFacility input)
    {
        if (string.IsNullOrWhiteSpace(input.FacilityName)) return ServiceResult.Fail("Name is required.");
        if (input.OpenDays <= 0 || input.OpenDays > SportsFacility.AllDays) return ServiceResult.Fail("Select at least one day the facility is open.");
        if (input.CloseTime <= input.OpenTime) return ServiceResult.Fail("Closing time must be after opening time.");
        if (input.SlotMinutes < 15 || input.SlotMinutes > 240) return ServiceResult.Fail("Slot length must be between 15 and 240 minutes.");
        if (input.IsShared && input.Capacity < 2) return ServiceResult.Fail("Shared facilities need a capacity of at least 2.");
        if (!input.IsShared) input.Capacity = 1;

        lock (_db.Sync)
        {
            if (_db.SportsFacilities.Any(f => f.FacilityId != input.FacilityId && f.FacilityName.ToLower() == input.FacilityName.Trim().ToLower()))
                return ServiceResult.Fail("A facility with this name already exists.");
            if (input.FacilityId == 0)
            {
                input.FacilityName = input.FacilityName.Trim();
                if (string.IsNullOrWhiteSpace(input.Location)) input.Location = "Campus";
                _db.SportsFacilities.Add(input);
                _db.SaveChanges();
                _log.Log(adminId, "FacilityCreated", input.FacilityId);
                return ServiceResult.Ok($"{input.FacilityName} was added.", input.FacilityId);
            }
            var f = GetFacilityInformation(input.FacilityId);
            if (f == null) return ServiceResult.Fail("Facility not found.");
            f.FacilityName = input.FacilityName.Trim();
            f.SportTypeId = input.SportTypeId;
            f.OpenTime = input.OpenTime; f.CloseTime = input.CloseTime; f.SlotMinutes = input.SlotMinutes;
            f.OpenDays = input.OpenDays;
            f.IsShared = input.IsShared; f.Capacity = input.Capacity;
            f.AvailabilityStatus = input.AvailabilityStatus;
            f.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
            _db.SaveChanges();
            _log.Log(adminId, "FacilityUpdated", f.FacilityId);
            if (f.AvailabilityStatus == FacilityStatus.Maintenance)
            {
                var (bookings, activities) = CancelUpcomingAtFacility(f, "is under maintenance");
                if (bookings + activities > 0)
                {
                    _log.Log(adminId, "FacilityMaintenanceCancellations", f.FacilityId);
                    return ServiceResult.Ok($"{f.FacilityName} was updated. {activities} activity(ies) and {bookings} reservation(s) were cancelled and the students were notified.", f.FacilityId);
                }
            }
            return ServiceResult.Ok($"{f.FacilityName} was updated.", f.FacilityId);
        }
    }

    /// <summary>
    /// Cancels everything at the facility that hasn't started yet and notifies each student once (caller holds the lock).
    /// Activities (also at shared facilities, which have no booking of their own) close their requests and waiting list.
    /// </summary>
    private (int Bookings, int Activities) CancelUpcomingAtFacility(SportsFacility f, string reason)
    {
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var activities = _db.SportActivities.Where(a => a.FacilityId == f.FacilityId && a.Status == ActivityStatus.Open && a.ActivityDate >= today)
            .ToList().Where(a => a.StartsAt > now).ToList();
        var reservations = _db.FacilityReservations.Where(r => r.FacilityId == f.FacilityId && r.ReservationStatus == ReservationStatus.Confirmed && r.ReservationDate >= today)
            .ToList().Where(r => r.StartsAt > now).ToList();
        var messages = new List<(int UserId, NotificationType Type, string Text, string Link)>();

        foreach (var a in activities)
        {
            a.Status = ActivityStatus.Cancelled;
            var requests = _db.ParticipationRequests.Where(r => r.ActivityId == a.ActivityId &&
                (r.RequestStatus == RequestStatus.Accepted || r.RequestStatus == RequestStatus.Pending)).ToList();
            var waiting = _db.WaitingList.Where(w => w.ActivityId == a.ActivityId && w.WaitingStatus == WaitingStatus.Waiting).ToList();
            foreach (var u in requests.Select(r => r.UserId).Concat(waiting.Select(w => w.UserId)).Append(a.CreatorId).Distinct())
                messages.Add((u, NotificationType.ActivityCancelled,
                    $"{a.Title} on {a.ActivityDate:ddd d MMM} was cancelled because {f.FacilityName} {reason}.", $"/Activities/Details/{a.ActivityId}"));
            foreach (var r in requests.Where(r => r.RequestStatus == RequestStatus.Pending)) r.RequestStatus = RequestStatus.Cancelled;
            foreach (var w in waiting) w.WaitingStatus = WaitingStatus.Left;
        }
        foreach (var r in reservations)
        {
            r.ReservationStatus = ReservationStatus.Cancelled;
            if (r.ActivityId == null)   // activity bookings: already told about the activity
                messages.Add((r.UserId, NotificationType.General,
                    $"Your reservation at {f.FacilityName} on {r.ReservationDate:ddd d MMM} at {r.StartTime:HH\\:mm} was cancelled because the facility {reason}.", "/Facilities"));
        }
        _db.SaveChanges();
        foreach (var m in messages) _notify.CreateNotification(m.UserId, m.Type, m.Text, m.Link);
        return (reservations.Count(r => r.ActivityId == null), activities.Count);
    }

    public ServiceResult DeleteFacility(int adminId, int facilityId)
    {
        lock (_db.Sync)
        {
            var f = GetFacilityInformation(facilityId);
            if (f == null) return ServiceResult.Fail("Facility not found.");
            var (bookings, activities) = CancelUpcomingAtFacility(f, "was removed");
            foreach (var t in _db.ClubTrainingSchedules.Where(t => t.FacilityId == facilityId).ToList()) _db.ClubTrainingSchedules.Remove(t);
            _db.SportsFacilities.Remove(f);
            _db.SaveChanges();
            _log.Log(adminId, "FacilityDeleted", facilityId);
            return ServiceResult.Ok(bookings + activities == 0 ? $"{f.FacilityName} was deleted."
                : $"{f.FacilityName} was deleted. {activities} activity(ies) and {bookings} reservation(s) were cancelled and the students were notified.");
        }
    }

    // ---------------- training schedules
    public List<ClubTrainingSchedule> GetClubTrainingSchedules(int? facilityId = null)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return _db.ClubTrainingSchedules
            .Where(t => (facilityId == null || t.FacilityId == facilityId) && t.EffectiveEndDate >= today)
            .ToList()
            .OrderBy(t => ((int)t.DayOfWeek + 6) % 7).ThenBy(t => t.StartTime).ToList();
    }

    public ClubTrainingSchedule? GetTrainingScheduleDetails(int id) => _db.ClubTrainingSchedules.FirstOrDefault(t => t.TrainingId == id);

    public ServiceResult CheckTrainingScheduleConflict(int facilityId, DayOfWeek day, TimeOnly start, TimeOnly end, DateOnly rangeFrom, DateOnly until, int? ignoreTrainingId = null)
    {
        var f = GetFacilityInformation(facilityId);
        if (f == null) return ServiceResult.Fail("Facility not found.");
        if (end <= start) return ServiceResult.Fail("End time must be after start time.");
        if (!f.IsOpenOn(day)) return ServiceResult.Fail($"{f.FacilityName} is closed on {day}s (open {f.OpenDaysLabel}).");
        if (start < f.OpenTime || end > f.CloseTime) return ServiceResult.Fail($"{f.FacilityName} is open {f.OpenTime:HH\\:mm}–{f.CloseTime:HH\\:mm}.");

        var clash = _db.ClubTrainingSchedules.FirstOrDefault(t => t.TrainingId != ignoreTrainingId && t.FacilityId == facilityId && t.DayOfWeek == day &&
            t.StartTime < end && start < t.EndTime && t.EffectiveStartDate <= until && rangeFrom <= t.EffectiveEndDate);
        if (clash != null)
        {
            var club = _db.Clubs.FirstOrDefault(c => c.ClubId == clash.ClubId)?.DisplayName;
            return ServiceResult.Fail($"Conflicts with {club} training on {day} {clash.StartTime:HH\\:mm}–{clash.EndTime:HH\\:mm}.");
        }
        var nowDate = DateOnly.FromDateTime(DateTime.Today);
        var firstDay = rangeFrom > nowDate ? rangeFrom : nowDate;
        var resCount = _db.FacilityReservations.Where(r => r.FacilityId == facilityId && r.ReservationStatus == ReservationStatus.Confirmed &&
                r.ReservationDate >= firstDay && r.ReservationDate <= until && r.StartTime < end && start < r.EndTime)
            .ToList().Count(r => r.ReservationDate.DayOfWeek == day); // weekday check in C#
        if (resCount > 0) return ServiceResult.Fail($"{resCount} existing reservation(s) overlap with this time on {day}s. Choose another time.");
        return ServiceResult.Ok();
    }

    public ServiceResult CreateTrainingSchedule(int adminId, int clubId, int facilityId, IEnumerable<DayOfWeek> days, TimeOnly start, TimeOnly end, bool weekly, DateOnly? validUntil)
    {
        var dayList = days.Distinct().ToList();
        if (!_db.Clubs.Any(c => c.ClubId == clubId && c.IsActive)) return ServiceResult.Fail("Please choose an active club / team.");
        if (dayList.Count == 0) return ServiceResult.Fail("Select at least one day.");
        var today = DateOnly.FromDateTime(DateTime.Today);
        var until = weekly ? (validUntil ?? today.AddMonths(3)) : today.AddDays(6);
        if (until < today) return ServiceResult.Fail("'Valid until' must be in the future.");

        lock (_db.Sync)
        {
            foreach (var d in dayList)
            {
                var check = CheckTrainingScheduleConflict(facilityId, d, start, end, today, until);
                if (!check.Succeeded) return check;
            }
            foreach (var d in dayList)
                _db.ClubTrainingSchedules.Add(new ClubTrainingSchedule { ClubId = clubId, FacilityId = facilityId, DayOfWeek = d, StartTime = start, EndTime = end, EffectiveStartDate = today, EffectiveEndDate = until });
            _db.SaveChanges();
            _log.Log(adminId, "TrainingScheduleCreated", clubId);
        }
        return ServiceResult.Ok("Training schedule saved.");
    }

    public ServiceResult UpdateTrainingSchedule(int adminId, int trainingId, int clubId, int facilityId, DayOfWeek day, TimeOnly start, TimeOnly end, DateOnly validUntil)
    {
        lock (_db.Sync)
        {
            var t = GetTrainingScheduleDetails(trainingId);
            if (t == null) return ServiceResult.Fail("Schedule not found.");
            if (validUntil < DateOnly.FromDateTime(DateTime.Today) || validUntil < t.EffectiveStartDate) return ServiceResult.Fail("'Valid until' must be in the future.");
            // keeping the current (possibly inactive) club is fine, switching needs an active one
            if (clubId != t.ClubId && !_db.Clubs.Any(c => c.ClubId == clubId && c.IsActive))
                return ServiceResult.Fail("Please choose an active club / team.");
            var check = CheckTrainingScheduleConflict(facilityId, day, start, end, t.EffectiveStartDate, validUntil, trainingId);
            if (!check.Succeeded) return check;
            t.ClubId = clubId; t.FacilityId = facilityId; t.DayOfWeek = day; t.StartTime = start; t.EndTime = end; t.EffectiveEndDate = validUntil;
            _db.SaveChanges();
            _log.Log(adminId, "TrainingScheduleUpdated", t.TrainingId);
        }
        return ServiceResult.Ok("Training schedule updated.");
    }

    public ServiceResult DeleteTrainingSchedule(int adminId, int trainingId)
    {
        lock (_db.Sync)
        {
            var t = GetTrainingScheduleDetails(trainingId);
            if (t == null) return ServiceResult.Fail("Schedule not found.");
            _db.ClubTrainingSchedules.Remove(t);
            _db.SaveChanges();
            _log.Log(adminId, "TrainingScheduleDeleted", trainingId);
        }
        return ServiceResult.Ok("Training removed.");
    }

    // ---------------- clubs / teams (Admin → Clubs)
    public List<Club> GetAllClubs() =>
        _db.Clubs.OrderByDescending(c => c.IsActive).ThenBy(c => c.ClubName).ThenBy(c => c.Category).ToList();

    public Club? GetClub(int id) => _db.Clubs.FirstOrDefault(c => c.ClubId == id);

    /// <summary>How much a club is used: current/future weekly trainings, approved representatives, activities organized as the club.</summary>
    public (int Trainings, int Representatives, int Activities) GetClubUsage(int clubId)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return (
            _db.ClubTrainingSchedules.Count(t => t.ClubId == clubId && t.EffectiveEndDate >= today),
            _db.ClubRepresentativeAuthorizations.Count(a => a.ClubId == clubId && a.AuthorizationStatus == AuthorizationStatus.Approved),
            _db.SportActivities.Count(a => a.ClubId == clubId));
    }

    /// <summary>True if anything (also past trainings / applications / activities) refers to the club → it can't be deleted.</summary>
    public bool ClubHasRecords(int clubId) =>
        _db.ClubTrainingSchedules.Any(t => t.ClubId == clubId)
        || _db.ClubRepresentativeAuthorizations.Any(a => a.ClubId == clubId)
        || _db.SportActivities.Any(a => a.ClubId == clubId);

    public ServiceResult SaveClub(int adminId, Club input)
    {
        var name = (input.ClubName ?? "").Trim();
        if (name.Length == 0) return ServiceResult.Fail("Club / team name is required.");
        if (name.Length > 100) return ServiceResult.Fail("The name can be at most 100 characters.");
        if (input.Description != null && input.Description.Length > 300) return ServiceResult.Fail("The description can be at most 300 characters.");
        if (input.SportTypeId != null && !_db.SportTypes.Any(s => s.SportTypeId == input.SportTypeId)) return ServiceResult.Fail("Please choose a sport.");

        lock (_db.Sync)
        {
            if (_db.Clubs.Any(c => c.ClubId != input.ClubId && c.ClubName.ToLower() == name.ToLower() && c.Category == input.Category))
                return ServiceResult.Fail(input.Category == ClubCategory.Mixed
                    ? $"A club named \"{name}\" already exists."
                    : $"A {(input.Category == ClubCategory.Men ? "men's" : "women's")} team named \"{name}\" already exists.");

            var c = input.ClubId == 0 ? new Club() : GetClub(input.ClubId);
            if (c == null) return ServiceResult.Fail("Club not found.");
            c.ClubName = name;
            c.Category = input.Category;
            c.SportTypeId = input.SportTypeId;
            c.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
            c.IsActive = input.IsActive;
            if (c.ClubId == 0) _db.Clubs.Add(c);
            _db.SaveChanges();
            _log.Log(adminId, input.ClubId == 0 ? "ClubCreated" : "ClubUpdated", c.ClubId);
            return ServiceResult.Ok($"{c.DisplayName} was {(input.ClubId == 0 ? "added" : "updated")}.", c.ClubId);
        }
    }

    /// <summary>Deactivate = hide from new trainings / applications / "organize as"; existing records are kept.</summary>
    public ServiceResult SetClubActive(int adminId, int clubId, bool active)
    {
        lock (_db.Sync)
        {
            var c = GetClub(clubId);
            if (c == null) return ServiceResult.Fail("Club not found.");
            c.IsActive = active;
            _db.SaveChanges();
            _log.Log(adminId, active ? "ClubActivated" : "ClubDeactivated", c.ClubId);
            return ServiceResult.Ok(active ? $"{c.DisplayName} is active again." : $"{c.DisplayName} was deactivated. Its existing trainings are kept.");
        }
    }

    /// <summary>Only clubs that were never used can be deleted (trainings / representatives / activities would lose their club).</summary>
    public ServiceResult DeleteClub(int adminId, int clubId)
    {
        lock (_db.Sync)
        {
            var c = GetClub(clubId);
            if (c == null) return ServiceResult.Fail("Club not found.");
            if (ClubHasRecords(clubId)) return ServiceResult.Fail($"{c.DisplayName} has trainings, representatives or activities. Deactivate it instead.");
            _db.Clubs.Remove(c);
            _db.SaveChanges();
            _log.Log(adminId, "ClubDeleted", clubId);
            return ServiceResult.Ok($"{c.DisplayName} was deleted.");
        }
    }
}
