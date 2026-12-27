using InPlay.Models.Entities;
using InPlay.Services;
using InPlay.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

[Authorize(Policy = "AdminOnly")]
public class AdminController : BaseController
{
    private readonly FacilityTrainingService _admin;
    private readonly ReservationService _reservations;
    private readonly ClubRepService _clubs;
    private readonly UserService _users;
    private readonly AttendanceService _attendance;
    private readonly PolicyService _policy;

    public AdminController(FacilityTrainingService admin, ReservationService reservations, ClubRepService clubs, UserService users,
        AttendanceService attendance, PolicyService policy)
    { _admin = admin; _reservations = reservations; _clubs = clubs; _users = users; _attendance = attendance; _policy = policy; }

    public IActionResult Index() => RedirectToAction(nameof(Facilities));

    // ---------------- 12 · Facilities Management (+ 12b delete confirm)
    [HttpGet]
    public IActionResult Facilities(int? delete = null)
    {
        var vm = BuildFacilitiesPage();
        if (delete != null) vm.DeleteCandidate = _admin.GetFacilityInformation(delete.Value);
        return View(vm);
    }

    // ---------------- 12c · Add Facility / 12d · Edit Facility (separate pages, same form)
    [HttpGet]
    public IActionResult AddFacility() =>
        View("FacilityForm", new FacilityFormPage { Form = new FacilityEditVm { SportTypeId = _users.GetSportTypes().FirstOrDefault()?.SportTypeId, OpenDays = SportsFacility.WeekMondayFirst.ToList() }, Sports = _users.GetSportTypes() });

    [HttpPost]
    public IActionResult AddFacility(FacilityEditVm form)
    {
        form.FacilityId = 0; // always a new facility
        return SaveFacilityForm(form, "Facility added");
    }

    [HttpGet]
    public IActionResult EditFacility(int id)
    {
        var f = _admin.GetFacilityInformation(id);
        if (f == null) return NotFound();
        return View("FacilityForm", new FacilityFormPage { Form = ToEdit(f), Sports = _users.GetSportTypes() });
    }

    [HttpPost]
    public IActionResult EditFacility(int id, FacilityEditVm form)
    {
        form.FacilityId = id;
        return SaveFacilityForm(form, "Changes saved");
    }

    private IActionResult SaveFacilityForm(FacilityEditVm form, string successTitle)
    {
        var result = _admin.SaveFacility(CurrentUserId, new SportsFacility
        {
            FacilityId = form.FacilityId, FacilityName = form.FacilityName ?? "", SportTypeId = form.SportTypeId, Description = form.Description,
            OpenTime = form.OpenTime, CloseTime = form.CloseTime, SlotMinutes = form.SlotMinutes,
            OpenDays = SportsFacility.ToOpenDays(form.OpenDays),
            IsShared = form.IsShared, Capacity = form.Capacity, AvailabilityStatus = form.AvailabilityStatus
        });
        if (!result.Succeeded)
            return View("FacilityForm", new FacilityFormPage { Form = form, Sports = _users.GetSportTypes(), Error = result.Message });
        ToastOk(successTitle, result.Message);
        return RedirectToAction(nameof(Facilities));
    }

    [HttpPost]
    public IActionResult DeleteFacility(int id)
    {
        Toast(_admin.DeleteFacility(CurrentUserId, id), "Facility deleted");
        return RedirectToAction(nameof(Facilities));
    }

    private AdminFacilitiesPage BuildFacilitiesPage()
    {
        var facilities = _reservations.GetSportsFacilities();
        return new AdminFacilitiesPage
        {
            Facilities = facilities,
            FacilityCount = facilities.Count,
            ReservationsThisWeek = _reservations.ReservationsThisWeek(),
            WeeklyTrainings = _admin.GetClubTrainingSchedules().Count,
            PendingRequests = _clubs.PendingCount(),
            Sports = _users.GetSportTypes()
        };
    }

    private static FacilityEditVm ToEdit(SportsFacility f) => new()
    {
        FacilityId = f.FacilityId, FacilityName = f.FacilityName, SportTypeId = f.SportTypeId, OpenTime = f.OpenTime,
        CloseTime = f.CloseTime, OpenDays = f.OpenDayList, SlotMinutes = f.SlotMinutes, IsShared = f.IsShared, Capacity = f.IsShared ? f.Capacity : 20,
        AvailabilityStatus = f.AvailabilityStatus, Description = f.Description
    };

    // ---------------- Clubs / teams (list, add, edit, activate/deactivate, delete)
    [HttpGet]
    public IActionResult Clubs(string filter = "all", int? delete = null)
    {
        var sports = _users.GetSportTypes().ToDictionary(s => s.SportTypeId, s => s.SportName);
        var rows = _admin.GetAllClubs().Select(c =>
        {
            var (trainings, reps, activities) = _admin.GetClubUsage(c.ClubId);
            return new ClubRowVm
            {
                Club = c, Trainings = trainings, Representatives = reps, Activities = activities, HasRecords = _admin.ClubHasRecords(c.ClubId),
                Sport = c.SportTypeId != null && sports.TryGetValue(c.SportTypeId.Value, out var n) ? n : "—"
            };
        }).ToList();

        var vm = new AdminClubsPage
        {
            Filter = filter,
            ActiveCount = rows.Count(r => r.Club.IsActive),
            MenCount = rows.Count(r => r.Club.IsActive && r.Club.Category == ClubCategory.Men),
            WomenCount = rows.Count(r => r.Club.IsActive && r.Club.Category == ClubCategory.Women),
            InactiveCount = rows.Count(r => !r.Club.IsActive),
            DeleteCandidate = delete == null ? null : rows.FirstOrDefault(r => r.Club.ClubId == delete),
            Rows = filter switch
            {
                "men" => rows.Where(r => r.Club.IsActive && r.Club.Category == ClubCategory.Men).ToList(),
                "women" => rows.Where(r => r.Club.IsActive && r.Club.Category == ClubCategory.Women).ToList(),
                "mixed" => rows.Where(r => r.Club.IsActive && r.Club.Category == ClubCategory.Mixed).ToList(),
                "inactive" => rows.Where(r => !r.Club.IsActive).ToList(),
                _ => rows
            }
        };
        return View(vm);
    }

    [HttpGet]
    public IActionResult AddClub() => View("ClubForm", new ClubFormPage { Sports = _users.GetSportTypes() });

    [HttpPost]
    public IActionResult AddClub(ClubEditVm form)
    {
        form.ClubId = 0; // always a new club
        return SaveClubForm(form, "Club added");
    }

    [HttpGet]
    public IActionResult EditClub(int id)
    {
        var c = _admin.GetClub(id);
        if (c == null) return NotFound();
        var form = new ClubEditVm { ClubId = c.ClubId, ClubName = c.ClubName, Category = c.Category, SportTypeId = c.SportTypeId, Description = c.Description, IsActive = c.IsActive };
        return View("ClubForm", new ClubFormPage { Form = form, Sports = _users.GetSportTypes() });
    }

    [HttpPost]
    public IActionResult EditClub(int id, ClubEditVm form)
    {
        form.ClubId = id;
        return SaveClubForm(form, "Changes saved");
    }

    private IActionResult SaveClubForm(ClubEditVm form, string successTitle)
    {
        var result = _admin.SaveClub(CurrentUserId, new Club
        {
            ClubId = form.ClubId, ClubName = form.ClubName ?? "", Category = form.Category,
            SportTypeId = form.SportTypeId, Description = form.Description, IsActive = form.IsActive
        });
        if (!result.Succeeded)
            return View("ClubForm", new ClubFormPage { Form = form, Sports = _users.GetSportTypes(), Error = result.Message });
        ToastOk(successTitle, result.Message);
        return RedirectToAction(nameof(Clubs));
    }

    [HttpPost]
    public IActionResult SetClubActive(int id, bool active, string filter = "all")
    {
        Toast(_admin.SetClubActive(CurrentUserId, id, active), active ? "Club activated" : "Club deactivated");
        return RedirectToAction(nameof(Clubs), new { filter });
    }

    [HttpPost]
    public IActionResult DeleteClub(int id)
    {
        Toast(_admin.DeleteClub(CurrentUserId, id), "Club deleted");
        return RedirectToAction(nameof(Clubs));
    }

    // ---------------- 13 · Training Schedules (list)
    [HttpGet]
    public IActionResult TrainingSchedules(int? facilityId) => View(BuildTrainingPage(facilityId));

    // ---------------- 13b · New Training Schedule / 13c · Edit Training (separate pages, same form)
    [HttpGet]
    public IActionResult NewTraining(int? facilityId, DayOfWeek? day)
    {
        var page = BuildTrainingForm(new TrainingFormVm { ValidUntil = DateOnly.FromDateTime(DateTime.Today.AddMonths(3)) }, facilityId);
        page.Form.ClubId = page.Clubs.FirstOrDefault()?.ClubId ?? 0;
        page.Form.FacilityId = facilityId ?? page.Facilities.FirstOrDefault()?.FacilityId ?? 0;
        if (day != null) page.Form.Days.Add(day.Value);
        return View("TrainingForm", page);
    }

    [HttpPost]
    public IActionResult NewTraining(TrainingFormVm form, int? filterFacilityId)
    {
        form.TrainingId = 0;
        var result = _admin.CreateTrainingSchedule(CurrentUserId, form.ClubId, form.FacilityId, form.Days, form.Start, form.End, form.Weekly, form.ValidUntil);
        return AfterTrainingSave(result, form, filterFacilityId);
    }

    [HttpGet]
    public IActionResult EditTraining(int id, int? filterFacilityId)
    {
        var t = _admin.GetTrainingScheduleDetails(id);
        if (t == null) return NotFound();
        var form = new TrainingFormVm { TrainingId = t.TrainingId, ClubId = t.ClubId, FacilityId = t.FacilityId, Days = new() { t.DayOfWeek }, Start = t.StartTime, End = t.EndTime, Weekly = true, ValidUntil = t.EffectiveEndDate };
        return View("TrainingForm", BuildTrainingForm(form, filterFacilityId));
    }

    [HttpPost]
    public IActionResult EditTraining(int id, TrainingFormVm form, int? filterFacilityId)
    {
        form.TrainingId = id;
        var result = form.Days.Count != 1
            ? ServiceResult.Fail("Choose exactly one day when editing a training.")
            : _admin.UpdateTrainingSchedule(CurrentUserId, id, form.ClubId, form.FacilityId, form.Days[0], form.Start, form.End,
                form.ValidUntil ?? DateOnly.FromDateTime(DateTime.Today.AddMonths(3)));
        return AfterTrainingSave(result, form, filterFacilityId);
    }

    private IActionResult AfterTrainingSave(ServiceResult result, TrainingFormVm form, int? filterFacilityId)
    {
        if (!result.Succeeded)
        {
            var page = BuildTrainingForm(form, filterFacilityId);
            page.Error = result.Message;
            return View("TrainingForm", page);
        }
        ToastOk(form.TrainingId > 0 ? "Training updated" : "Schedule saved", "Facility slots are blocked automatically for these times.");
        return RedirectToAction(nameof(TrainingSchedules), new { facilityId = filterFacilityId });
    }

    private TrainingFormPage BuildTrainingForm(TrainingFormVm form, int? filterFacilityId) => new()
    {
        Form = form,
        FilterFacilityId = filterFacilityId,
        Facilities = _reservations.GetSportsFacilities(),
        Clubs = _admin.GetClubs(alsoInclude: form.TrainingId > 0 ? form.ClubId : null)
    };

    [HttpPost]
    public IActionResult DeleteTraining(int id, int? filterFacilityId)
    {
        Toast(_admin.DeleteTrainingSchedule(CurrentUserId, id));
        return RedirectToAction(nameof(TrainingSchedules), new { facilityId = filterFacilityId });
    }

    private AdminTrainingPage BuildTrainingPage(int? facilityId)
    {
        var vm = new AdminTrainingPage
        {
            FacilityId = facilityId,
            Facilities = _reservations.GetSportsFacilities(),
            Clubs = _admin.GetClubs()
        };
        foreach (var d in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            vm.ByDay[d] = new();
        foreach (var t in _admin.GetClubTrainingSchedules(facilityId))
        {
            if (!vm.ByDay.ContainsKey(t.DayOfWeek)) vm.ByDay[t.DayOfWeek] = new();
            vm.ByDay[t.DayOfWeek].Add(new TrainingItemVm { Training = t, Club = _reservations.ClubName(t.ClubId), Facility = _reservations.GetFacility(t.FacilityId)?.FacilityName ?? "" });
        }
        return vm;
    }

    // ---------------- 16 · Reservations calendar (read-only, same grid as the student Facilities page)
    [HttpGet]
    public IActionResult Reservations(int? facilityId, DateOnly? week, DateOnly? date, TimeOnly? time)
    {
        var facilities = _reservations.GetSportsFacilities();
        if (facilities.Count == 0) return View("~/Views/Facilities/NoFacilities.cshtml");
        var facility = facilities.FirstOrDefault(f => f.FacilityId == facilityId) ?? facilities[0];
        var weekStart = ReservationService.WeekStartOf(week ?? date ?? DateOnly.FromDateTime(DateTime.Today));
        var grid = _reservations.GetFacilityAvailability(facility.FacilityId, weekStart, 0);
        var bookings = _reservations.GetWeekBookings(facility.FacilityId, weekStart);

        var vm = new AdminReservationsPage { Facilities = facilities, Grid = grid, WeekTotal = bookings.Count };
        foreach (var c in grid.Cells.Values)
        {
            int n = bookings.Count(r => r.ReservationDate == c.Date && r.StartTime < c.End && c.Start < r.EndTime);
            if (n > 0) vm.Counts[(c.Date, c.Start)] = n;
        }
        if (date != null && time != null && grid.Cells.TryGetValue((date.Value, time.Value), out var sel))
        {
            vm.SelDate = sel.Date; vm.SelTime = sel.Start;
            vm.Selected = _reservations.DescribeBookings(bookings.Where(r => r.ReservationDate == sel.Date && r.StartTime < sel.End && sel.Start < r.EndTime));
        }
        return View(vm);
    }

    // ---------------- 15 · Attendance / no-shows
    [HttpGet]
    public IActionResult Attendance(string tab = "review")
    {
        var vm = new AdminAttendancePage
        {
            Tab = tab is "attended" or "noshows" or "restricted" ? tab : "review",
            RestrictionDays = _policy.RestrictionDays,
            ToReview = _attendance.GetToReview(),
            Attended = _attendance.GetAttendedRecent(),
            NoShows = _attendance.GetNoShows(),
            Restricted = _attendance.GetRestrictedStudents()
        };
        return View(vm);
    }

    [HttpPost]
    public IActionResult MarkAttended(int id)
    {
        Toast(_attendance.MarkAttended(CurrentUserId, id));
        return RedirectToAction(nameof(Attendance));
    }

    [HttpPost]
    public IActionResult MarkNoShow(int id, string? tab)
    {
        Toast(_attendance.MarkNoShow(CurrentUserId, id), "Marked as not attended");
        // stay on the "Attended" tab when the mark was changed from there
        return RedirectToAction(nameof(Attendance), new { tab = tab == "attended" ? "attended" : "review" });
    }

    [HttpPost]
    public IActionResult UndoNoShow(int id)
    {
        Toast(_attendance.UndoNoShow(CurrentUserId, id), "Marked as attended");
        return RedirectToAction(nameof(Attendance), new { tab = "noshows" });
    }

    // ---------------- 14 · Club Representative Requests
    [HttpGet]
    public IActionResult RepRequests(string tab = "pending")
    {
        AuthorizationStatus? status = tab switch
        {
            "approved" => AuthorizationStatus.Approved,
            "rejected" => AuthorizationStatus.Rejected,
            "all" => null,
            _ => AuthorizationStatus.Pending
        };
        var rows = _clubs.GetRequests(status).Select(a => new RepRequestRowVm
        {
            Auth = a,
            User = _users.GetUserById(a.UserId)!,
            Club = _clubs.ClubName(a.ClubId)
        }).Where(r => r.User != null).ToList();
        return View(new AdminRepRequestsPage { Tab = status == null ? "all" : tab, PendingCount = _clubs.PendingCount(), Rows = rows });
    }

    [HttpPost]
    public IActionResult ReviewRep(int id, bool approve, string? tab)
    {
        Toast(_clubs.Review(CurrentUserId, id, approve), approve ? "Request approved" : "Request rejected");
        return RedirectToAction(nameof(RepRequests), new { tab = tab ?? "pending" });
    }

    [HttpPost]
    public IActionResult RevokeRep(int id, string? tab)
    {
        Toast(_clubs.RevokeClubRepresentativePermission(CurrentUserId, id), "Permission revoked");
        return RedirectToAction(nameof(RepRequests), new { tab = tab ?? "approved" });
    }
}
