using InPlay.Data;
using InPlay.Models.Entities;
using InPlay.ViewModels;

namespace InPlay.Services;

/// <summary>Activity Management Module (SDD 4.2)</summary>
public class ActivityService
{
    private readonly AppDbContext _db;
    private readonly ParticipationService _participation;
    private readonly RatingXpService _xp;
    private readonly ClubRepService _clubs;
    private readonly ReservationService _reservations;
    private readonly PolicyService _policy;
    private readonly NotificationService _notify;
    private readonly ActivityLogService _log;

    public ActivityService(AppDbContext db, ParticipationService participation, RatingXpService xp, ClubRepService clubs,
        ReservationService reservations, PolicyService policy, NotificationService notify, ActivityLogService log)
    {
        _db = db; _participation = participation; _xp = xp; _clubs = clubs;
        _reservations = reservations; _policy = policy; _notify = notify; _log = log;
    }

    /// <summary>Marks finished activities as Completed and awards XP (idempotent).</summary>
    public void RefreshStatuses()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var nowTime = TimeOnly.FromDateTime(DateTime.Now);
        // "ended" written with columns so it translates to SQL (EndsAt is a computed C# property)
        if (!_db.SportActivities.Any(a => a.Status == ActivityStatus.Open && (a.ActivityDate < today || (a.ActivityDate == today && a.EndTime <= nowTime)))) return;
        lock (_db.Sync)
        {
            foreach (var a in _db.SportActivities.Where(a => a.Status == ActivityStatus.Open && (a.ActivityDate < today || (a.ActivityDate == today && a.EndTime <= nowTime))).ToList())
            {
                a.Status = ActivityStatus.Completed;
                // pending requests / waiting list entries expire
                foreach (var r in _db.ParticipationRequests.Where(r => r.ActivityId == a.ActivityId && r.RequestStatus == RequestStatus.Pending).ToList()) r.RequestStatus = RequestStatus.Cancelled;
                foreach (var w in _db.WaitingList.Where(w => w.ActivityId == a.ActivityId && w.WaitingStatus == WaitingStatus.Waiting).ToList()) w.WaitingStatus = WaitingStatus.Left;
                _db.SaveChanges();
                _xp.AwardCompletionXp(a);
            }
        }
    }

    public SportActivity? GetActivityDetails(int id) => _db.SportActivities.FirstOrDefault(a => a.ActivityId == id);

    public string SportName(int sportTypeId) => _db.SportTypes.FirstOrDefault(s => s.SportTypeId == sportTypeId)?.SportName ?? "Other";

    /// <summary>Name shown for an activity: the typed name for "Other" activities (e.g. "Frisbee"), otherwise the sport type.</summary>
    public string SportName(SportActivity a) =>
        string.IsNullOrWhiteSpace(a.CustomSportName) ? SportName(a.SportTypeId) : a.CustomSportName;

    public const string OtherSportName = "Other";
    public bool IsOtherSport(int sportTypeId) => _db.SportTypes.Any(s => s.SportTypeId == sportTypeId && s.SportName == OtherSportName);

    public string HostName(SportActivity a) =>
        a.ClubId != null ? _clubs.ClubName(a.ClubId.Value) : _db.Users.FirstOrDefault(u => u.UserId == a.CreatorId)?.FullName ?? "Student";

    public ActivityCardVm BuildCard(SportActivity a, int userId, string? reason = null)
    {
        var (state, pos) = _participation.CheckParticipationStatus(userId, a);
        return new ActivityCardVm
        {
            Activity = a,
            SportName = SportName(a),
            HostName = HostName(a),
            HostUserId = a.CreatorId,
            HostIsClub = a.ClubId != null,
            Accepted = _participation.AcceptedCount(a.ActivityId),
            Waiting = _participation.GetWaitingList(a.ActivityId).Count,
            State = state,
            WaitingPosition = pos,
            Reason = reason
        };
    }

    // ---------------- listing / filtering
    /// <summary>Open activities that haven't started yet (loaded into memory; further filtering is done in C#).</summary>
    public List<SportActivity> GetAvailableActivities()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var nowTime = TimeOnly.FromDateTime(DateTime.Now);
        return _db.SportActivities
            .Where(a => a.Status == ActivityStatus.Open && (a.ActivityDate > today || (a.ActivityDate == today && a.StartTime > nowTime)))
            .OrderBy(a => a.ActivityDate).ThenBy(a => a.StartTime)
            .ToList();
    }

    /// <summary>Text prepared for searching: lowercase and without accents, so "istanbul" finds "İstanbul" and "sile" finds "Şile".</summary>
    public static string SearchText(string text)
    {
        var letters = text.Normalize(System.Text.NormalizationForm.FormD)   // "Ş" → "S" + cedilla, "İ" → "I" + dot
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark);
        return string.Concat(letters).Replace('ı', 'i').ToLowerInvariant();
    }

    public List<SportActivity> FilterActivities(ActivityFilter f)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        IEnumerable<SportActivity> q = GetAvailableActivities();

        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var term = SearchText(f.Q.Trim());
            q = q.Where(a => SearchText(a.Title).Contains(term) || SearchText(a.Location).Contains(term)
                || SearchText(SportName(a)).Contains(term) || SearchText(HostName(a)).Contains(term));
        }
        if (f.Sports.Count > 0) q = q.Where(a => f.Sports.Contains(a.SportTypeId));
        if (f.Campus == "on") q = q.Where(a => !a.IsOffCampus);
        if (f.Campus == "off") q = q.Where(a => a.IsOffCampus);
        q = f.Date switch
        {
            "today" => q.Where(a => a.ActivityDate == today),
            "tomorrow" => q.Where(a => a.ActivityDate == today.AddDays(1)),
            "week" => q.Where(a => a.ActivityDate <= today.AddDays(7)),
            "weekend" => q.Where(a => a.ActivityDate <= today.AddDays(7) && (a.ActivityDate.DayOfWeek == DayOfWeek.Saturday || a.ActivityDate.DayOfWeek == DayOfWeek.Sunday)),
            _ => q
        };
        q = f.Time switch
        {
            "morning" => q.Where(a => a.StartTime.Hour < 12),
            "afternoon" => q.Where(a => a.StartTime.Hour >= 12 && a.StartTime.Hour < 17),
            "evening" => q.Where(a => a.StartTime.Hour >= 17),
            _ => q
        };
        if (f.FacilityId == -1) q = q.Where(a => a.IsOffCampus);            // "Off campus" option
        else if (f.FacilityId != null) q = q.Where(a => a.FacilityId == f.FacilityId);
        if (f.Skill != null) q = q.Where(a => a.SkillLevel == f.Skill || a.SkillLevel == SkillLevel.AllLevels);
        return q.OrderBy(a => a.StartsAt).ToList();
    }

    public List<SportActivity> GetActivitiesByUser(int userId) =>
        _db.SportActivities.Where(a => a.CreatorId == userId && a.Status == ActivityStatus.Open).OrderBy(a => a.ActivityDate).ThenBy(a => a.StartTime).ToList();

    public int OrganizedCount(int userId) => _db.SportActivities.Count(a => a.CreatorId == userId && a.Status != ActivityStatus.Cancelled);

    // ---------------- create / update / cancel
    public Dictionary<string, string> Validate(int userId, ActivityForm f, int currentParticipants)
    {
        var e = new Dictionary<string, string>();
        if (!_db.SportTypes.Any(s => s.SportTypeId == f.SportTypeId)) e["SportTypeId"] = "Choose a sport.";
        else if (IsOtherSport(f.SportTypeId))
        {
            var name = f.CustomSportName?.Trim() ?? "";
            if (name.Length < 2) e["CustomSportName"] = "Write which sport it is (e.g. Frisbee).";
            else if (name.Length > 40) e["CustomSportName"] = "The sport name can be at most 40 characters.";
        }
        if (string.IsNullOrWhiteSpace(f.Title)) e["Title"] = "Title is required.";
        else if (f.Title.Trim().Length > 80) e["Title"] = "Title can be at most 80 characters.";
        if (f.Date == null) e["Date"] = "Date is required.";
        if (f.StartTime == null) e["StartTime"] = "Start time is required.";
        if (f.Date != null && f.StartTime != null && f.Date.Value.ToDateTime(f.StartTime.Value) <= DateTime.Now) e["Date"] = "Choose a date and time in the future.";
        if (f.DurationMinutes < 15 || f.DurationMinutes > 480) e["DurationMinutes"] = "Duration must be between 15 and 480 minutes.";
        else if (f.StartTime != null && f.StartTime.Value.AddMinutes(f.DurationMinutes) <= f.StartTime.Value) e["DurationMinutes"] = "The activity must end on the same day.";
        if (f.Date != null && f.StartTime != null && !e.ContainsKey("DurationMinutes") &&
            _policy.FindTimeConflict(userId, f.Date.Value, f.StartTime.Value, f.StartTime.Value.AddMinutes(f.DurationMinutes), f.ActivityId == 0 ? null : f.ActivityId) is string busy)
            e["StartTime"] = $"You already have {busy} at this time.";
        if (f.Capacity <= 0) e["Capacity"] = "Capacity must be a positive number.";
        else if (f.Capacity < 2) e["Capacity"] = "Capacity must be at least 2 players.";
        else if (f.Capacity > 100) e["Capacity"] = "Capacity can be at most 100.";
        else if (f.Capacity < currentParticipants) e["Capacity"] = $"Can’t be lower than current participants ({currentParticipants}).";
        if (f.IsOffCampus)
        {
            if (string.IsNullOrWhiteSpace(f.OffCampusLocation)) e["Location"] = "Enter the location.";
        }
        else if (f.FacilityId == null || !_db.SportsFacilities.Any(x => x.FacilityId == f.FacilityId)) e["Location"] = "Choose a campus facility.";
        else if (f.Date != null && f.StartTime != null && !e.ContainsKey("DurationMinutes"))
        {
            var check = _reservations.CheckFacilityForActivity(f.FacilityId.Value, f.Date.Value, f.StartTime.Value, f.StartTime.Value.AddMinutes(f.DurationMinutes),
                f.ActivityId == 0 ? null : f.ActivityId);
            if (!check.Succeeded) e["Location"] = check.Message;
        }
        if (f.OrganizeAs != 0)
        {
            // new activities can only be organized as an active club; editing keeps the original organizer
            bool allowed = f.ActivityId == 0
                ? _clubs.GetAuthorizedClubs(userId).Any(c => c.ClubId == f.OrganizeAs)
                : _clubs.CheckClubRepresentativePermission(userId, f.OrganizeAs);
            if (!allowed) e["OrganizeAs"] = "You are not an approved representative of this club.";
        }
        if (f.Description?.Length > 1000) e["Description"] = "Description can be at most 1000 characters.";
        return e;
    }

    private void Apply(SportActivity a, ActivityForm f)
    {
        a.SportTypeId = f.SportTypeId;
        a.CustomSportName = IsOtherSport(f.SportTypeId) ? f.CustomSportName?.Trim() : null; // only kept for "Other"
        a.Title = f.Title.Trim();
        a.ActivityDate = f.Date!.Value;
        a.StartTime = f.StartTime!.Value;
        a.EndTime = f.StartTime.Value.AddMinutes(f.DurationMinutes);
        a.IsOffCampus = f.IsOffCampus;
        a.FacilityId = f.IsOffCampus ? null : f.FacilityId;
        a.Location = f.IsOffCampus ? f.OffCampusLocation!.Trim()
            : _db.SportsFacilities.First(x => x.FacilityId == f.FacilityId).FacilityName;
        // coordinates only for off-campus places, and only if both are valid
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var num = System.Globalization.NumberStyles.Float;
        bool okLat = double.TryParse(f.Latitude, num, inv, out var lat) && lat is >= -90 and <= 90;
        bool okLng = double.TryParse(f.Longitude, num, inv, out var lng) && lng is >= -180 and <= 180;
        bool validPoint = okLat && okLng;
        a.Latitude = f.IsOffCampus && validPoint ? Math.Round(lat, 6) : null;
        a.Longitude = f.IsOffCampus && validPoint ? Math.Round(lng, 6) : null;
        a.Capacity = f.Capacity;
        a.SkillLevel = f.SkillLevel;
        a.Description = string.IsNullOrWhiteSpace(f.Description) ? null : f.Description.Trim();
    }

    public (ServiceResult result, Dictionary<string, string> errors) CreateActivity(int userId, ActivityForm f)
    {
        var restriction = _policy.CheckNotRestricted(userId);
        if (!restriction.Succeeded) return (restriction, new());
        var errors = Validate(userId, f, 0);
        if (errors.Count > 0) return (ServiceResult.Fail("Please fix the highlighted fields"), errors);
        lock (_db.Sync)
        {
            // re-check inside the lock so two students can't take the same slot at the same moment
            errors = Validate(userId, f, 0);
            if (errors.Count > 0) return (ServiceResult.Fail("Please fix the highlighted fields"), errors);
            var a = new SportActivity { CreatorId = userId, ClubId = f.OrganizeAs == 0 ? null : f.OrganizeAs };
            Apply(a, f);
            _db.SportActivities.Add(a);
            _db.SaveChanges();
            _participation.AddOrganizerAsParticipant(a);
            _policy.CloseOverlappingRequests(userId, a.ActivityDate, a.StartTime, a.EndTime, a.Title, a.ActivityId);
            _reservations.SyncActivityReservation(a);
            _log.Log(userId, "ActivityCreated", a.ActivityId);
            return (ServiceResult.Ok($"{a.Title} was published.", a.ActivityId), errors);
        }
    }

    public (ServiceResult result, Dictionary<string, string> errors) UpdateActivity(int userId, ActivityForm f)
    {
        var a = GetActivityDetails(f.ActivityId);
        if (a == null || a.CreatorId != userId) return (ServiceResult.Fail("Activity not found."), new());
        if (a.Status != ActivityStatus.Open || a.StartsAt <= DateTime.Now) return (ServiceResult.Fail("Only activities that haven't started yet can be edited."), new());
        f.OrganizeAs = a.ClubId ?? 0; // organizer can't be changed after publishing
        int current = _participation.AcceptedCount(a.ActivityId);
        var errors = Validate(userId, f, current);
        if (errors.Count > 0) return (ServiceResult.Fail("Please fix the highlighted fields"), errors);
        lock (_db.Sync)
        {
            bool changedWhenWhere = a.ActivityDate != f.Date || a.StartTime != f.StartTime ||
                a.EndTime != f.StartTime!.Value.AddMinutes(f.DurationMinutes) || a.IsOffCampus != f.IsOffCampus ||
                a.FacilityId != (f.IsOffCampus ? null : f.FacilityId) || (f.IsOffCampus && a.Location != f.OffCampusLocation?.Trim());
            Apply(a, f);
            _db.SaveChanges();
            _reservations.SyncActivityReservation(a);
            _participation.UpdateWaitingList(a); // capacity may have increased
            if (changedWhenWhere) _policy.CloseOverlappingRequests(userId, a.ActivityDate, a.StartTime, a.EndTime, a.Title, a.ActivityId);
            if (changedWhenWhere)
                foreach (var p in _participation.GetActivityParticipants(a.ActivityId).Where(p => p.UserId != userId))
                    _notify.CreateNotification(p.UserId, NotificationType.ActivityUpdated,
                        $"{a.Title} was updated: {a.ActivityDate:ddd d MMM} · {a.StartTime:HH\\:mm} · {a.Location}", $"/Activities/Details/{a.ActivityId}");
            _log.Log(userId, "ActivityUpdated", a.ActivityId);
            return (ServiceResult.Ok("Changes saved."), errors);
        }
    }

    public ServiceResult DeleteActivity(int userId, int activityId)
    {
        lock (_db.Sync)
        {
            var a = GetActivityDetails(activityId);
            if (a == null || a.CreatorId != userId) return ServiceResult.Fail("Activity not found.");
            if (a.Status != ActivityStatus.Open || a.StartsAt <= DateTime.Now) return ServiceResult.Fail("Only activities that haven't started yet can be cancelled.");
            a.Status = ActivityStatus.Cancelled;
            var affected = _db.ParticipationRequests.Where(r => r.ActivityId == a.ActivityId &&
                (r.RequestStatus == RequestStatus.Accepted || r.RequestStatus == RequestStatus.Pending) && r.UserId != userId).Select(r => r.UserId)
                .ToList().Concat(_participation.GetWaitingList(a.ActivityId).Select(w => w.UserId)).Distinct().ToList();
            foreach (var w in _participation.GetWaitingList(a.ActivityId)) w.WaitingStatus = WaitingStatus.Left;
            foreach (var r in _db.ParticipationRequests.Where(r => r.ActivityId == a.ActivityId && r.RequestStatus == RequestStatus.Pending).ToList()) r.RequestStatus = RequestStatus.Cancelled;
            _db.SaveChanges();
            _reservations.SyncActivityReservation(a); // frees the facility slot
            foreach (var u in affected)
                _notify.CreateNotification(u, NotificationType.ActivityCancelled, $"{a.Title} on {a.ActivityDate:ddd d MMM} was cancelled by the organizer", "/Activities");
            _log.Log(userId, "ActivityCancelled", a.ActivityId);
            return ServiceResult.Ok($"{a.Title} was cancelled.");
        }
    }

    public ActivityForm ToForm(SportActivity a) => new()
    {
        ActivityId = a.ActivityId,
        OrganizeAs = a.ClubId ?? 0,
        SportTypeId = a.SportTypeId,
        CustomSportName = a.CustomSportName,
        Title = a.Title,
        Date = a.ActivityDate,
        StartTime = a.StartTime,
        DurationMinutes = (int)(a.EndTime - a.StartTime).TotalMinutes,
        IsOffCampus = a.IsOffCampus,
        FacilityId = a.FacilityId,
        OffCampusLocation = a.IsOffCampus ? a.Location : null,
        Latitude = a.Latitude?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Longitude = a.Longitude?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Capacity = a.Capacity,
        SkillLevel = a.SkillLevel,
        Description = a.Description
    };
}
