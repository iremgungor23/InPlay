using InPlay.Services;
using InPlay.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

[Authorize(Policy = "StudentOnly")]
public class ActivitiesController : BaseController
{
    private readonly ActivityService _activities;
    private readonly ParticipationService _participation;
    private readonly UserService _users;
    private readonly RatingXpService _xp;
    private readonly ReservationService _reservations;
    private readonly ClubRepService _clubs;

    public ActivitiesController(ActivityService activities, ParticipationService participation, UserService users,
        RatingXpService xp, ReservationService reservations, ClubRepService clubs)
    {
        _activities = activities; _participation = participation; _users = users;
        _xp = xp; _reservations = reservations; _clubs = clubs;
    }

    // ---------------- 04 · Explore Activities (+ 04b sport filter)
    [HttpGet]
    public IActionResult Index([FromQuery] ActivityFilter filter)
    {
        _activities.RefreshStatuses();
        var list = _activities.FilterActivities(filter);
        return View(new ExplorePage
        {
            Filter = filter,
            Cards = list.Select(a => _activities.BuildCard(a, CurrentUserId)).ToList(),
            Sports = _users.GetSportTypes(),
            Facilities = _reservations.GetSportsFacilities(),
            TotalOpen = _activities.GetAvailableActivities().Count()
        });
    }

    // ---------------- 05 · Activity Detail
    [HttpGet]
    public IActionResult Details(int id)
    {
        _activities.RefreshStatuses();
        var a = _activities.GetActivityDetails(id);
        if (a == null) return NotFound();
        PersonVm Person(int userId)
        {
            var (avg, _) = _xp.GetParticipantRatings(userId);
            return new PersonVm { UserId = userId, Name = userId == CurrentUserId ? "You" : _users.GetName(userId), Rating = avg };
        }
        var organizer = Person(a.CreatorId);
        organizer.Name = _users.GetName(a.CreatorId);
        var vm = new ActivityDetailPage
        {
            Card = _activities.BuildCard(a, CurrentUserId),
            Organizer = organizer,
            OrganizerActivities = _activities.OrganizedCount(a.CreatorId),
            Participants = _participation.GetActivityParticipants(a.ActivityId).Select(p => Person(p.UserId)).ToList(),
            WaitingList = _participation.GetWaitingList(a.ActivityId).Select(w => Person(w.UserId)).ToList(),
            FacilityName = a.FacilityId == null ? null : _reservations.GetFacility(a.FacilityId.Value)?.FacilityName,
            CanRate = _xp.CanRate(CurrentUserId, a)
        };
        return View(vm);
    }

    // ---------------- participation actions (used by cards and the detail page)
    [HttpPost]
    public IActionResult Join(int id, string? returnUrl)
    {
        Toast(_participation.SendParticipationRequest(CurrentUserId, id));
        return BackTo(returnUrl, nameof(Details), "Activities", new { id });
    }

    [HttpPost]
    public IActionResult JoinWaitingList(int id, string? returnUrl)
    {
        Toast(_participation.JoinWaitingList(CurrentUserId, id));
        return BackTo(returnUrl, nameof(Details), "Activities", new { id });
    }

    [HttpPost]
    public IActionResult LeaveWaitingList(int id, string? returnUrl)
    {
        Toast(_participation.LeaveWaitingList(CurrentUserId, id));
        return BackTo(returnUrl, nameof(Details), "Activities", new { id });
    }

    [HttpPost]
    public IActionResult CancelRequest(int id, string? returnUrl)
    {
        Toast(_participation.CancelRequest(CurrentUserId, id));
        return BackTo(returnUrl, nameof(Details), "Activities", new { id });
    }

    [HttpPost]
    public IActionResult Leave(int id, string? returnUrl)
    {
        Toast(_participation.LeaveActivity(CurrentUserId, id));
        return BackTo(returnUrl, nameof(Details), "Activities", new { id });
    }

    // ---------------- 06 · Create Activity / 06b validation
    [HttpGet]
    public IActionResult Create(int? facilityId, DateOnly? date, TimeOnly? time)
    {
        var form = new ActivityForm
        {
            Date = DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
            StartTime = new TimeOnly(18, 30),
            IsOffCampus = true // Create Activity from the menu = off-campus activity; campus facilities are booked from the Facilities calendar
        };
        var prefs = _users.GetUserPreferences(CurrentUserId);
        if (prefs.Count > 0) form.SportTypeId = prefs[0];

        // Coming from the facility calendar: pre-fill facility, day, time, slot length and sport
        var facility = facilityId == null ? null : _reservations.GetFacility(facilityId.Value);
        if (facility != null && date != null && time != null)
        {
            form.IsOffCampus = false;
            form.FromCalendar = true;
            form.FacilityId = facility.FacilityId;
            form.Date = date;
            form.StartTime = time;
            form.DurationMinutes = facility.SlotMinutes;
            if (facility.SportTypeId != null) form.SportTypeId = facility.SportTypeId.Value;
        }
        return View("Form", BuildFormPage(form, new()));
    }

    [HttpPost]
    public IActionResult Create(ActivityForm form)
    {
        var (result, errors) = _activities.CreateActivity(CurrentUserId, form);
        if (!result.Succeeded)
        {
            if (errors.Count == 0) Toast(result);
            return View("Form", BuildFormPage(form, errors));
        }
        ToastOk("Activity published", result.Message);
        return RedirectToAction("Index", "MyActivities", new { tab = "organizing", activityId = result.Id });
    }

    // ---------------- 06c · Edit Activity
    [HttpGet]
    public IActionResult Edit(int id)
    {
        var a = _activities.GetActivityDetails(id);
        if (a == null || a.CreatorId != CurrentUserId) return NotFound();
        return View("Form", BuildFormPage(_activities.ToForm(a), new()));
    }

    [HttpPost]
    public IActionResult Edit(ActivityForm form)
    {
        var (result, errors) = _activities.UpdateActivity(CurrentUserId, form);
        if (!result.Succeeded)
        {
            if (errors.Count == 0) { Toast(result); return RedirectToAction("Index", "MyActivities"); }
            return View("Form", BuildFormPage(form, errors));
        }
        ToastOk("Changes saved", "Participants were notified about any time or place changes.");
        return RedirectToAction("Index", "MyActivities", new { tab = "organizing", activityId = form.ActivityId });
    }

    [HttpPost]
    public IActionResult Cancel(int id)
    {
        Toast(_activities.DeleteActivity(CurrentUserId, id), "Activity cancelled");
        return RedirectToAction("Index", "MyActivities", new { tab = "organizing" });
    }

    /// <summary>AJAX: "✓ Available at this time" hint on the Create/Edit form.</summary>
    [HttpGet]
    public IActionResult CheckFacility(int facilityId, DateOnly date, TimeOnly start, int duration, int? activityId)
    {
        if (duration <= 0) return Json(new { ok = false, message = "Enter a duration." });
        var r = _reservations.CheckFacilityForActivity(facilityId, date, start, start.AddMinutes(duration), activityId);
        return Json(new { ok = r.Succeeded, message = r.Message });
    }

    private ActivityFormPage BuildFormPage(ActivityForm form, Dictionary<string, string> errors)
    {
        var page = new ActivityFormPage
        {
            Form = form,
            Errors = errors,
            Sports = _users.GetSportTypes(),
            Facilities = _reservations.GetSportsFacilities(),
            Clubs = _clubs.GetAuthorizedClubs(CurrentUserId)
        };
        if (form.ActivityId > 0)
        {
            page.CurrentParticipants = _participation.AcceptedCount(form.ActivityId);
            var a = _activities.GetActivityDetails(form.ActivityId);
            if (a?.ClubId != null) page.ClubName = _clubs.ClubName(a.ClubId.Value);
        }
        if (!form.IsOffCampus && form.FacilityId != null && form.Date != null && form.StartTime != null && form.DurationMinutes > 0)
        {
            var r = _reservations.CheckFacilityForActivity(form.FacilityId.Value, form.Date.Value, form.StartTime.Value, form.StartTime.Value.AddMinutes(form.DurationMinutes),
                form.ActivityId == 0 ? null : form.ActivityId);
            page.FacilityCheck = r.Message; page.FacilityCheckOk = r.Succeeded;
        }
        return page;
    }
}
