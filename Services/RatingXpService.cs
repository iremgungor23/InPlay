using System.Globalization;
using InPlay.Data;
using InPlay.Models.Entities;
using Microsoft.Extensions.Options;

namespace InPlay.Services;

public enum LeaderboardPeriod { Week, Month, Semester, AllTime }

public record LeaderboardRow(int Rank, int UserId, int Xp, int Played);

/// <summary>One line of an activity's XP summary (Count &gt; 1 e.g. for several 5★ ratings).</summary>
public record XpLine(string Label, int Points, int Count);

/// <summary>Rating & XP Management Module (SDD 4.2)</summary>
public class RatingXpService
{
    private readonly AppDbContext _db;
    private readonly NotificationService _notify;
    public RatingXpService(AppDbContext db, NotificationService notify) { _db = db; _notify = notify; }

    // ---------------- XP
    public int GetUserXP(int userId) => _db.XpRecords.Where(x => x.UserId == userId).Sum(x => x.Points);

    private void AddXp(int userId, int? activityId, int points, string reason, DateTime? at = null)
    {
        _db.XpRecords.Add(new XpRecord { UserId = userId, ActivityId = activityId, Points = points, Reason = reason, EarnedAt = at ?? DateTime.UtcNow });
    }

    private bool HasXp(int userId, int? activityId, string reason) =>
        _db.XpRecords.Any(x => x.UserId == userId && x.ActivityId == activityId && x.Reason == reason);

    /// <summary>Called when an activity becomes Completed (caller holds the lock).</summary>
    public void AwardCompletionXp(SportActivity a, bool notify = true)
    {
        if (_db.FacilityReservations.Any(r => r.ActivityId == a.ActivityId && r.ReservationStatus == ReservationStatus.NoShow)) return;
        var participants = _db.ParticipationRequests
            .Where(r => r.ActivityId == a.ActivityId && r.RequestStatus == RequestStatus.Accepted && r.Attended != false)
            .Select(r => r.UserId).ToList();
        int week = ISOWeek.GetWeekOfYear(a.ActivityDate.ToDateTime(TimeOnly.MinValue));
        foreach (var u in participants)
        {
            bool organizer = u == a.CreatorId;
            string reason = organizer ? "Organized activity" : "Completed activity";
            if (HasXp(u, a.ActivityId, reason)) continue;

            bool firstOfWeek = !_db.XpRecords
                .Where(x => x.UserId == u && x.ActivityId != null && (x.Reason == "Organized activity" || x.Reason == "Completed activity"))
                .Select(x => x.EarnedAt).ToList() // week check in C# (not translatable to SQL)
                .Any(t => ISOWeek.GetWeekOfYear(t.ToLocalTime()) == week && ISOWeek.GetYear(t.ToLocalTime()) == ISOWeek.GetYear(a.ActivityDate.ToDateTime(TimeOnly.MinValue)));

            var at = a.EndsAt.ToUniversalTime();
            AddXp(u, a.ActivityId, organizer ? XpRules.OrganizeActivity : XpRules.CompleteActivity, reason, at);
            if (firstOfWeek) AddXp(u, a.ActivityId, XpRules.FirstActivityOfWeek, "First activity of the week", at);
            if (notify) _notify.CreateNotification(u, NotificationType.RateReminder,
                $"Rate your teammates from {a.Title} and earn +{XpRules.RateTeammates} XP", "/MyActivities?tab=completed");
        }
        _db.SaveChanges();
    }

    public int XpForActivity(int userId, int activityId) =>
        _db.XpRecords.Where(x => x.UserId == userId && x.ActivityId == activityId).Sum(x => x.Points);

    /// <summary>Where the XP of one activity came from (one line per reason, e.g. "5★ rating received ×2").</summary>
    public List<XpLine> XpBreakdown(int userId, int activityId) =>
        _db.XpRecords.Where(x => x.UserId == userId && x.ActivityId == activityId)
            .ToList()
            .GroupBy(x => x.Reason)
            .Select(g => new XpLine(XpReasonLabel(g.Key), g.Sum(x => x.Points), g.Count()))
            .OrderByDescending(l => l.Points)
            .ToList();

    /// <summary>Reasons are stored as short codes; this turns them into the text shown to the student.</summary>
    private static string XpReasonLabel(string reason) => reason switch
    {
        "Organized activity" => "Organized the activity",
        "Completed activity" => "Completed the activity",
        "First activity of the week" => "First activity of the week",
        "Rated teammates" => "Rated all players",
        "Received 5★ rating" => "5★ rating received",
        _ => reason
    };

    // ---------------- Ratings
    /// <summary>The admin marked the activity's facility booking as "not attended" (nobody showed up).</summary>
    private bool IsNoShow(int activityId) =>
        _db.FacilityReservations.Any(r => r.ActivityId == activityId && r.ReservationStatus == ReservationStatus.NoShow);

    public bool CanRate(int userId, SportActivity a) =>
        a.Status == ActivityStatus.Completed && !IsNoShow(a.ActivityId) &&
        _db.ParticipationRequests.Any(r => r.ActivityId == a.ActivityId && r.UserId == userId && r.RequestStatus == RequestStatus.Accepted && r.Attended != false);

    public List<int> GetTeammates(int userId, int activityId) =>
        IsNoShow(activityId) ? new() :   // nobody showed up → nobody to rate
        _db.ParticipationRequests.Any(r => r.ActivityId == activityId && r.UserId == userId && r.Attended == false) ? new() :   // absent → nobody to rate
        _db.ParticipationRequests.Where(r => r.ActivityId == activityId && r.RequestStatus == RequestStatus.Accepted && r.UserId != userId && r.Attended != false)
            .Select(r => r.UserId).ToList();

    public Dictionary<int, int> GetMyRatings(int userId, int activityId) =>
        _db.Ratings.Where(r => r.ActivityId == activityId && r.ReviewerId == userId)
            .ToDictionary(r => r.ReviewedUserId, r => r.RatingScore);

    public int RatedCount(int userId, int activityId) => _db.Ratings.Count(r => r.ActivityId == activityId && r.ReviewerId == userId &&
        !_db.ParticipationRequests.Any(p => p.ActivityId == activityId && p.UserId == r.ReviewedUserId && p.Attended == false));   // absent players are not counted

    public ServiceResult SubmitParticipantRatings(int userId, SportActivity a, Dictionary<int, int> scores)
    {
        if (!CanRate(userId, a)) return ServiceResult.Fail("You can only rate players of activities you completed.");
        lock (_db.Sync)
        {
            var teammates = GetTeammates(userId, a.ActivityId).ToHashSet();
            var already = GetMyRatings(userId, a.ActivityId);
            int saved = 0;
            foreach (var (target, score) in scores)
            {
                if (!teammates.Contains(target) || already.ContainsKey(target)) continue;
                if (score < 1 || score > 5) continue;
                _db.Ratings.Add(new Rating { ActivityId = a.ActivityId, ReviewerId = userId, ReviewedUserId = target, RatingScore = score });
                if (score == 5) AddXp(target, a.ActivityId, XpRules.FiveStarRating, "Received 5★ rating");
                saved++;
            }
            if (saved == 0) return ServiceResult.Fail("Select a star rating (1–5) for at least one player.");

            bool ratedAll = teammates.All(t => already.ContainsKey(t) || scores.TryGetValue(t, out var s) && s >= 1 && s <= 5);
            if (ratedAll && !HasXp(userId, a.ActivityId, "Rated teammates"))
                AddXp(userId, a.ActivityId, XpRules.RateTeammates, "Rated teammates");
            _db.SaveChanges();
            return ServiceResult.Ok(ratedAll ? $"Ratings submitted · +{XpRules.RateTeammates} XP" : "Ratings submitted");
        }
    }

    public (double? average, int count) GetParticipantRatings(int userId)
    {
        var list = _db.Ratings.Where(r => r.ReviewedUserId == userId).Select(r => r.RatingScore).ToList();
        return list.Count == 0 ? (null, 0) : (Math.Round(list.Average(), 1), list.Count);
    }

    public int PlayedCount(int userId) =>
        _db.ParticipationRequests.Count(r => r.UserId == userId && r.RequestStatus == RequestStatus.Accepted && r.Attended != false &&
            !_db.FacilityReservations.Any(f => f.ActivityId == r.ActivityId && f.ReservationStatus == ReservationStatus.NoShow) &&
            _db.SportActivities.Any(a => a.ActivityId == r.ActivityId && a.Status == ActivityStatus.Completed));

    // ---------------- Leaderboard
    public List<LeaderboardRow> GetLeaderboard(LeaderboardPeriod period)
    {
        DateTime start = period switch
        {
            LeaderboardPeriod.Week => DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7)),
            LeaderboardPeriod.Month => new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1),
            LeaderboardPeriod.Semester => SemesterStart(DateTime.Today),
            _ => DateTime.MinValue
        };
        var fromUtc = start == DateTime.MinValue ? DateTime.MinValue : start.ToUniversalTime();
        var allXp = _db.XpRecords.Where(x => x.EarnedAt >= fromUtc).GroupBy(x => x.UserId)
            .Select(g => new { UserId = g.Key, Xp = g.Sum(x => x.Points) }).ToDictionary(x => x.UserId, x => x.Xp);
        var students = _db.Users.Where(u => u.Role == Roles.Student && u.EmailVerified).Select(u => u.UserId).ToList();
        var rows = students
            .Select(id => new { id, xp = allXp.TryGetValue(id, out var v) ? v : 0 })
            .OrderByDescending(x => x.xp).ThenBy(x => x.id).ToList();
        return rows.Select((r, i) => new LeaderboardRow(i + 1, r.id, r.xp, PlayedCount(r.id))).ToList();
    }

    public static DateTime SemesterStart(DateTime d) =>
        d.Month >= 9 ? new DateTime(d.Year, 9, 1) : d.Month >= 2 ? new DateTime(d.Year, 2, 1) : new DateTime(d.Year - 1, 9, 1);
}
