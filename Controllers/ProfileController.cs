using InPlay.Data;
using InPlay.Models.Entities;
using InPlay.Services;
using InPlay.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

[Authorize(Policy = "StudentOnly")]
public class ProfileController : BaseController
{
    private readonly AppDbContext _db;
    private readonly UserService _users;
    private readonly AuthService _auth;
    private readonly RatingXpService _xp;
    private readonly ClubRepService _clubs;
    private readonly ActivityService _activities;

    public ProfileController(AppDbContext db, UserService users, AuthService auth, RatingXpService xp, ClubRepService clubs, ActivityService activities)
    { _db = db; _users = users; _auth = auth; _xp = xp; _clubs = clubs; _activities = activities; }

    // ---------------- 10 · Profile (+ 11 rate modal opened from activity history)
    [HttpGet]
    public IActionResult Index(int? rate)
    {
        _activities.RefreshStatuses();
        int me = CurrentUserId;
        var user = _users.GetUserById(me)!;
        var (avg, count) = _xp.GetParticipantRatings(me);
        var acceptedIds = _db.ParticipationRequests.Where(r => r.UserId == me && r.RequestStatus == RequestStatus.Accepted).Select(r => r.ActivityId).ToHashSet();

        var vm = new ProfilePage
        {
            User = user,
            Rating = avg,
            RatingCount = count,
            Xp = _xp.GetUserXP(me),
            Played = _xp.PlayedCount(me),
            Sports = _users.GetUserPreferences(me).Select(id => _users.GetSportType(id)?.SportName ?? "").ToList(),
            Clubs = _clubs.GetUserApplications(me).Where(a => a.AuthorizationStatus != AuthorizationStatus.Rejected)
                .Select(a => (a, _clubs.ClubName(a.ClubId))).ToList(),
            History = _db.SportActivities.Where(a => acceptedIds.Contains(a.ActivityId) && a.Status == ActivityStatus.Completed)
                .OrderByDescending(a => a.ActivityDate).ThenByDescending(a => a.EndTime).Take(10).ToList()
                .Select(a =>
                {
                    int mates = _xp.GetTeammates(me, a.ActivityId).Count;
                    int rated = _xp.RatedCount(me, a.ActivityId);
                    return new HistoryRowVm
                    {
                        Activity = a,
                        Sport = _activities.SportName(a),
                        Xp = _xp.XpForActivity(me, a.ActivityId),
                        Rated = rated > 0,
                        CanRate = mates > 0 && rated < mates
                    };
                }).ToList()
        };
        if (rate != null)
        {
            var a = _activities.GetActivityDetails(rate.Value);
            if (a != null && _xp.CanRate(me, a))
                ViewData["Rate"] = new RatePanelVm
                {
                    Activity = a,
                    SportName = _activities.SportName(a),
                    Teammates = _xp.GetTeammates(me, a.ActivityId).Select(id => new PersonVm { UserId = id, Name = _users.GetName(id) }).ToList(),
                    Existing = _xp.GetMyRatings(me, a.ActivityId),
                    ReturnUrl = "/Profile"
                };
        }
        return View(vm);
    }

    // ---------------- 10b · Edit Profile
    [HttpGet]
    public IActionResult Edit()
    {
        var user = _users.GetUserById(CurrentUserId)!;
        var (first, last) = UserService.SplitName(user.FullName);
        return View(new EditProfileVm
        {
            FirstName = first, LastName = last, Email = user.Email,
            SportTypeIds = _users.GetUserPreferences(user.UserId), Sports = _users.GetSportTypes()
        });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(EditProfileVm vm)
    {
        var result = _users.UpdateUserProfile(CurrentUserId, vm.FirstName, vm.LastName, vm.SportTypeIds);
        if (!result.Succeeded)
        {
            vm.ProfileError = result.Message;
            vm.Email = _users.GetUserById(CurrentUserId)!.Email;
            vm.Sports = _users.GetSportTypes();
            return View(vm);
        }
        // refresh the name shown in the header
        await _auth.SignInAsync(HttpContext, _users.GetUserById(CurrentUserId)!);
        ToastOk("Profile updated");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordVm pw)
    {
        var result = _auth.ChangePassword(CurrentUserId, pw.CurrentPassword, pw.NewPassword, pw.ConfirmPassword);
        if (!result.Succeeded)
        {
            var user = _users.GetUserById(CurrentUserId)!;
            var (first, last) = UserService.SplitName(user.FullName);
            return View(nameof(Edit), new EditProfileVm
            {
                FirstName = first, LastName = last, Email = user.Email,
                SportTypeIds = _users.GetUserPreferences(user.UserId), Sports = _users.GetSportTypes(),
                PasswordError = result.Message
            });
        }
        // keep this device logged in; the sessions on other devices end
        await _auth.SignInAsync(HttpContext, _users.GetUserById(CurrentUserId)!);
        ToastOk("Password updated");
        return RedirectToAction(nameof(Edit));
    }

    // ---------------- 10c · Club Representative Application
    [HttpGet]
    public IActionResult ClubRep() => View(BuildClubRep(new ClubRepApplyVm()));

    [HttpPost]
    public IActionResult ClubRep(ClubRepApplyVm vm)
    {
        var result = _clubs.Apply(CurrentUserId, vm.ClubId, vm.ClubRole, vm.Note, vm.Confirm);
        if (!result.Succeeded)
        {
            vm.Error = result.Message;
            return View(BuildClubRep(vm));
        }
        ToastOk("Application submitted", "The Sports Office will review it in 2–3 working days.");
        return RedirectToAction(nameof(ClubRep));
    }

    private ClubRepApplyVm BuildClubRep(ClubRepApplyVm vm)
    {
        var mine = _clubs.GetAuthorizedClubs(CurrentUserId).Select(c => c.ClubId).ToHashSet();
        vm.Clubs = _db.Clubs.Where(c => c.IsActive && !mine.Contains(c.ClubId)).OrderBy(c => c.ClubName).ThenBy(c => c.Category).ToList();
        vm.Applications = _clubs.GetUserApplications(CurrentUserId).Select(a => (a, _clubs.ClubName(a.ClubId))).ToList();
        if (vm.ClubId == 0 && vm.Clubs.Count > 0) vm.ClubId = vm.Clubs[0].ClubId;
        return vm;
    }
}
