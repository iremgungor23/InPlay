using InPlay.Data;
using InPlay.Models.Entities;
using InPlay.Services;
using InPlay.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

[Authorize(Policy = "StudentOnly")]
public class MyActivitiesController : BaseController
{
    private readonly AppDbContext _db;
    private readonly ActivityService _activities;
    private readonly ParticipationService _participation;
    private readonly UserService _users;
    private readonly RatingXpService _xp;
    private readonly AttendanceService _attendance;
    private readonly PolicyService _policy;
    private readonly ReservationService _reservations;

    public MyActivitiesController(AppDbContext db, ActivityService activities, ParticipationService participation, UserService users,
                RatingXpService xp, AttendanceService attendance, PolicyService policy, ReservationService reservations)
    { _db = db; _activities = activities; _participation = participation; _users = users; _xp = xp; _attendance = attendance; _policy = policy; _reservations = reservations; }

    // ---------------- 07 · Organizing / 07b Joined / 07c Waiting / 07d Completed / 11 Rate modal
    [HttpGet]
    public IActionResult Index(string tab = "organizing", int? activityId = null, int? rate = null)
    {
        _activities.RefreshStatuses();
        int me = CurrentUserId;
        var vm = new MyActivitiesPage { Tab = tab };

        var organizing = _activities.GetActivitiesByUser(me);
        var joinedIds = _db.ParticipationRequests
            .Where(r => r.UserId == me && (r.RequestStatus == RequestStatus.Accepted || r.RequestStatus == RequestStatus.Pending))
            .Select(r => r.ActivityId).ToHashSet();
        var joined = _db.SportActivities.Where(a => joinedIds.Contains(a.ActivityId) && a.CreatorId != me && a.Status == ActivityStatus.Open)
            .OrderBy(a => a.ActivityDate).ThenBy(a => a.StartTime).ToList();
        var waitingIds = _db.WaitingList.Where(w => w.UserId == me && w.WaitingStatus == WaitingStatus.Waiting).Select(w => w.ActivityId).ToHashSet();
        var waiting = _db.SportActivities.Where(a => waitingIds.Contains(a.ActivityId) && a.Status == ActivityStatus.Open).OrderBy(a => a.ActivityDate).ThenBy(a => a.StartTime).ToList();

        vm.OrganizingCount = organizing.Count;
        vm.JoinedCount = joined.Count;
        vm.WaitingCount = waiting.Count;

        // facility bookings without an activity (e.g. a gym slot) – booked activities already show under Organizing
        var now = DateTime.Now;
        var reservations = _reservations.GetUserReservations(me)
            .Where(r => r.ActivityId == null && r.ReservationStatus == ReservationStatus.Confirmed && r.StartsAt > now)
            .Select(r => (r, _reservations.GetFacility(r.FacilityId)?.FacilityName ?? "Removed facility")).ToList();
        vm.OrganizingCount += reservations.Count;   // one tab: my activities + my facility bookings

        switch (tab)
        {
            case "joined":
                vm.Joined = joined.Select(a => _activities.BuildCard(a, me)).ToList();
                break;
            case "waiting":
                vm.Waiting = waiting.Select(a => _activities.BuildCard(a, me)).ToList();
                break;
            case "completed":
                var acceptedIds = _db.ParticipationRequests.Where(r => r.UserId == me && r.RequestStatus == RequestStatus.Accepted).Select(r => r.ActivityId).ToHashSet();
                vm.Completed = _db.SportActivities.Where(a => acceptedIds.Contains(a.ActivityId) && a.Status == ActivityStatus.Completed)
                    .OrderByDescending(a => a.ActivityDate).ThenByDescending(a => a.EndTime)
                    .ToList()
                    .Select(a => new CompletedRowVm
                    {
                        Card = _activities.BuildCard(a, me),
                        XpEarned = _xp.XpForActivity(me, a.ActivityId),
                        XpLines = _xp.XpBreakdown(me, a.ActivityId),
                        RatedCount = _xp.RatedCount(me, a.ActivityId),
                        TeammateCount = _xp.GetTeammates(me, a.ActivityId).Count,
                        CanTakeAttendance = a.CreatorId == me && AttendanceService.CanTakeAttendance(a),
                        AbsentCount = a.CreatorId == me ? _attendance.GetActivityAttendance(a.ActivityId, me).Count(p => p.Attended == false) : 0,
                        AttendanceTaken = a.CreatorId == me && _attendance.GetActivityAttendance(a.ActivityId, me).Any(p => p.Attended != null)
                    }).ToList();
                if (rate != null) vm.Rate = BuildRatePanel(rate.Value, "/MyActivities?tab=completed");
                break;
            default:
                vm.Tab = "organizing";
                vm.Reservations = reservations;
                vm.Organizing = organizing.Select(a => _activities.BuildCard(a, me)).ToList();
                vm.PendingCounts = organizing.ToDictionary(a => a.ActivityId, a => _participation.GetParticipationRequests(a.ActivityId).Count);
                // no activity chosen → show the list; activity chosen → show its requests & participants
                vm.Selected = activityId == null ? null : vm.Organizing.FirstOrDefault(c => c.Activity.ActivityId == activityId);
                if (vm.Selected != null)
                {
                    int aid = vm.Selected.Activity.ActivityId;
                    vm.Requests = _participation.GetParticipationRequests(aid).Select(r =>
                    {
                        var (avg, _) = _xp.GetParticipantRatings(r.UserId);
                        return new RequestRowVm
                        {
                            Request = r,
                            Name = _users.GetName(r.UserId),
                            Sports = string.Join(", ", _users.GetUserPreferences(r.UserId).Take(2).Select(id => _users.GetSportType(id)?.SportName)),
                            Rating = avg,
                            Played = _xp.PlayedCount(r.UserId)
                        };
                    }).ToList();
                    vm.Participants = _participation.GetActivityParticipants(aid)
                        .Select(p => new PersonVm { UserId = p.UserId, Name = _users.GetName(p.UserId) }).ToList();
                }
                break;
        }
        return View(vm);
    }

    private RatePanelVm? BuildRatePanel(int activityId, string returnUrl)
    {
        var a = _activities.GetActivityDetails(activityId);
        if (a == null || !_xp.CanRate(CurrentUserId, a)) return null;
        return new RatePanelVm
        {
            Activity = a,
            SportName = _activities.SportName(a),
            Teammates = _xp.GetTeammates(CurrentUserId, a.ActivityId).Select(id => new PersonVm { UserId = id, Name = _users.GetName(id) }).ToList(),
            Existing = _xp.GetMyRatings(CurrentUserId, a.ActivityId),
            ReturnUrl = returnUrl
        };
    }

    // ---------------- 07e · Take attendance (organizer only)
    [HttpGet]
    public IActionResult Attendance(int id)
    {
        _activities.RefreshStatuses();
        var a = _activities.GetActivityDetails(id);
        if (a == null || a.CreatorId != CurrentUserId) return NotFound();
        return View(new ActivityAttendancePage
        {
            Activity = a,
            SportName = _activities.SportName(a),
            Participants = _attendance.GetActivityAttendance(a.ActivityId, CurrentUserId).Select(p => (p, _users.GetName(p.UserId))).ToList(),
            RestrictionDays = _policy.RestrictionDays,
            CanEdit = AttendanceService.CanTakeAttendance(a)
        });
    }

    [HttpPost]
    public IActionResult Attendance(int id, Dictionary<int, bool> attended)
    {
        var result = _attendance.SaveActivityAttendance(CurrentUserId, id, attended ?? new());
        Toast(result, "Attendance saved", "Attendance not saved");
        return result.Succeeded ? RedirectToAction(nameof(Index), new { tab = "completed" }) : RedirectToAction(nameof(Attendance), new { id });
    }

    [HttpPost]
    public IActionResult Accept(int requestId, int activityId)
    {
        Toast(_participation.ApproveParticipationRequest(CurrentUserId, requestId), errorTitle: "Couldn't accept");
        return RedirectToAction(nameof(Index), new { tab = "organizing", activityId });
    }

    [HttpPost]
    public IActionResult Reject(int requestId, int activityId)
    {
        Toast(_participation.RejectParticipationRequest(CurrentUserId, requestId));
        return RedirectToAction(nameof(Index), new { tab = "organizing", activityId });
    }

    [HttpPost]
    public IActionResult AcceptAll(int activityId)
    {
        var a = _activities.GetActivityDetails(activityId);
        if (a == null || a.CreatorId != CurrentUserId) return NotFound();
        Toast(_participation.AcceptAll(CurrentUserId, activityId));
        return RedirectToAction(nameof(Index), new { tab = "organizing", activityId });
    }

    [HttpPost]
    public IActionResult Remove(int activityId, int userId)
    {
        Toast(_participation.RemoveParticipant(CurrentUserId, activityId, userId));
        return RedirectToAction(nameof(Index), new { tab = "organizing", activityId });
    }

    [HttpPost]
    public IActionResult Rate(int activityId, Dictionary<int, int> scores, string? returnUrl)
    {
        var a = _activities.GetActivityDetails(activityId);
        if (a == null) return NotFound();
        Toast(_xp.SubmitParticipantRatings(CurrentUserId, a, scores ?? new()), errorTitle: "Ratings not saved");
        return BackTo(returnUrl, nameof(Index), "MyActivities", new { tab = "completed" });
    }
}
