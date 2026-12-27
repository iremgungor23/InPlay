using InPlay.Services;
using InPlay.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

[Authorize]
public class LeaderboardController : BaseController
{
    private readonly RatingXpService _xp;
    private readonly UserService _users;
    private readonly ActivityService _activities;

    public LeaderboardController(RatingXpService xp, UserService users, ActivityService activities)
    { _xp = xp; _users = users; _activities = activities; }

    // ---------------- 09 · Leaderboard
    [HttpGet]
    public IActionResult Index(LeaderboardPeriod period = LeaderboardPeriod.Month)
    {
        _activities.RefreshStatuses();
        var rows = _xp.GetLeaderboard(period);
        var vm = new LeaderboardPage
        {
            Period = period,
            Rows = rows.Take(7).Select(r => (r, _users.GetName(r.UserId))).ToList()
        };
        var mine = rows.FirstOrDefault(r => r.UserId == CurrentUserId);
        if (mine != null)
        {
            vm.Me = (mine, _users.GetName(mine.UserId));
            var above = rows.FirstOrDefault(r => r.Rank == mine.Rank - 1);
            if (above != null) vm.BehindXp = above.Xp - mine.Xp;
        }
        return View(vm);
    }
}
