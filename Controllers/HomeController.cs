using System.Diagnostics;
using InPlay.Data;
using InPlay.Helpers;
using InPlay.Models.Entities;
using InPlay.Services;
using InPlay.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

[Authorize]
public class HomeController : BaseController
{
    private readonly AppDbContext _db;
    private readonly ActivityService _activities;
    private readonly RecommendationService _recommend;
    private readonly RatingXpService _xp;
    private readonly ReservationService _reservations;

    public HomeController(AppDbContext db, ActivityService activities, RecommendationService recommend, RatingXpService xp, ReservationService reservations)
    { _db = db; _activities = activities; _recommend = recommend; _xp = xp; _reservations = reservations; }

    public IActionResult Index()
    {
        if (User.IsAdmin()) return RedirectToAction("Facilities", "Admin");
        _activities.RefreshStatuses();
        int me = CurrentUserId;
        var now = DateTime.Now;
        var weekEnd = DateTime.Today.AddDays(7);

        var vm = new HomePage
        {
            FirstName = UserService.SplitName(User.Identity?.Name ?? "").first,
            Recommended = _recommend.GetRecommendedActivities(me, 3)
        };

        // Upcoming: my activities (organizer / accepted / waiting) + my reservations
        var myAccepted = _db.ParticipationRequests.Where(r => r.UserId == me && r.RequestStatus == RequestStatus.Accepted).Select(r => r.ActivityId).ToHashSet();
        var myWaiting = _db.WaitingList.Where(w => w.UserId == me && w.WaitingStatus == WaitingStatus.Waiting).ToDictionary(w => w.ActivityId, w => w.Position);
        var items = new List<UpcomingItem>();
        foreach (var a in _activities.GetAvailableActivities().Where(a => myAccepted.Contains(a.ActivityId) || myWaiting.ContainsKey(a.ActivityId)))
        {
            string tag, css;
            if (a.CreatorId == me) { tag = "Organizer"; css = "tag-lime"; }
            else if (myWaiting.TryGetValue(a.ActivityId, out var pos)) { tag = $"Waiting list #{pos}"; css = "tag-orange"; }
            else { tag = "Joined"; css = "tag-green"; }
            items.Add(new UpcomingItem(a.StartsAt, a.Title, $"{Ui.Time(a.StartTime)} · {a.Location}", tag, css, $"/Activities/Details/{a.ActivityId}"));
        }
        foreach (var r in _reservations.GetUserReservations(me).Where(r => r.ReservationStatus == ReservationStatus.Confirmed && r.ActivityId == null && r.StartsAt > now)) // activity bookings already listed as the activity
        {
            var f = _reservations.GetFacility(r.FacilityId);
            items.Add(new UpcomingItem(r.StartsAt, $"{f?.FacilityName} booking", $"{Ui.Time(r.StartTime)}–{Ui.Time(r.EndTime)}", "Reservation", "tag-blue", "/Facilities/MyReservations"));
        }
        vm.Upcoming = items.OrderBy(i => i.When).Take(4).ToList();
        vm.ActivitiesThisWeek = items.Count(i => i.When <= weekEnd && i.Tag != "Reservation");
        vm.PendingRequests = _db.ParticipationRequests.Count(r => r.UserId == me && r.RequestStatus == RequestStatus.Pending);

        // Most recent completed activity that still has unrated teammates
        foreach (var a in _db.SportActivities.Where(a => a.Status == ActivityStatus.Completed && myAccepted.Contains(a.ActivityId))
                     .OrderByDescending(a => a.ActivityDate).ThenByDescending(a => a.EndTime).ToList())
        {
            int mates = _xp.GetTeammates(me, a.ActivityId).Count;
            if (mates > 0 && _xp.RatedCount(me, a.ActivityId) < mates && a.EndsAt > now.AddDays(-14))
            {
                vm.ToRate = a;
                vm.ToRateCount = mates - _xp.RatedCount(me, a.ActivityId);
                break;
            }
        }
        return View(vm);
    }

    [AllowAnonymous]
    public IActionResult Error() =>
        View(model: Activity.Current?.Id ?? HttpContext.TraceIdentifier);
}
