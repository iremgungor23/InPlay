using InPlay.Data;
using InPlay.Models.Entities;
using InPlay.ViewModels;

namespace InPlay.Services;

/// <summary>
/// Recommendation Management Module (SDD 4.2) – rule based:
///  +3 sport in the student's preferences
///  +2 sport the student played before
///  +2 players the student rated 5★ already joined
///  +1 skill level fits the student's history / all levels
///  +1 happens within the next 3 days
/// </summary>
public class RecommendationService
{
    private readonly AppDbContext _db;
    private readonly ActivityService _activities;
    private readonly ParticipationService _participation;

    public RecommendationService(AppDbContext db, ActivityService activities, ParticipationService participation)
    { _db = db; _activities = activities; _participation = participation; }

    public List<int> GetUserPreferences(int userId) =>
        _db.SportPreferences.Where(p => p.UserId == userId).Select(p => p.SportTypeId).ToList();

    public List<SportActivity> GetParticipationHistory(int userId)
    {
        var ids = _db.ParticipationRequests.Where(r => r.UserId == userId && r.RequestStatus == RequestStatus.Accepted).Select(r => r.ActivityId).ToHashSet();
        return _db.SportActivities.Where(a => ids.Contains(a.ActivityId) && a.Status == ActivityStatus.Completed).ToList();
    }

    public List<ActivityCardVm> GetRecommendedActivities(int userId, int take = 3)
    {
        var prefs = GetUserPreferences(userId).ToHashSet();
        var history = GetParticipationHistory(userId);
        var playedSports = history.GroupBy(a => a.SportTypeId).ToDictionary(g => g.Key, g => g.Count());
        var lovedPlayers = _db.Ratings.Where(r => r.ReviewerId == userId && r.RatingScore == 5).Select(r => r.ReviewedUserId).ToHashSet();
        var levels = history.Select(a => a.SkillLevel).ToHashSet();
        var soon = DateTime.Now.AddDays(3);

        var scored = new List<(SportActivity a, int score, string reason)>();
        foreach (var a in _activities.GetAvailableActivities())
        {
            if (_participation.CheckParticipationStatus(userId, a).state != UserActivityState.None) continue;
            int score = 0; string? reason = null;
            var participants = _participation.GetActivityParticipants(a.ActivityId).Select(p => p.UserId).ToList();
            string sport = _activities.SportName(a.SportTypeId);

            if (participants.Any(lovedPlayers.Contains)) { score += 2; reason = "Players you rated 5★ joined"; }
            if (playedSports.TryGetValue(a.SportTypeId, out var n)) { score += 2; reason ??= n >= 2 ? $"You play {sport.ToLower()} often" : $"You played {sport.ToLower()} before"; }
            if (prefs.Contains(a.SportTypeId)) { score += 3; reason ??= "Matches your preferences"; }
            if (a.SkillLevel == SkillLevel.AllLevels || levels.Contains(a.SkillLevel)) score += 1;
            if (a.StartsAt <= soon) score += 1;
            if (score >= 3) scored.Add((a, score, reason ?? "Happening soon"));
        }
        return scored.OrderByDescending(s => s.score).ThenBy(s => s.a.StartsAt).Take(take)
            .Select(s => _activities.BuildCard(s.a, userId, s.reason)).ToList();
    }
}
