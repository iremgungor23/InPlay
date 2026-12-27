using InPlay.Models.Entities;
using InPlay.Services;
using InPlay.ViewModels;

namespace InPlay.Tests;

/// <summary>XP rules (Section 3.3.3) and the rule-based recommendations (Section 3.3.6).</summary>
public class XpAndRecommendationTests
{
    [Fact]
    public void CompletedActivity_GivesOrganizerAndParticipantTheirXp()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var player = t.AddUser("Player");
        var a = t.AddActivity(organizer, 24, 4);
        t.AddParticipant(a, player);

        t.Xp.AwardCompletionXp(a, notify: false);

        // first activity of the week gives an extra 15 XP
        Assert.Equal(XpRules.OrganizeActivity + XpRules.FirstActivityOfWeek, t.Xp.GetUserXP(organizer.UserId));   // 30 + 15
        Assert.Equal(XpRules.CompleteActivity + XpRules.FirstActivityOfWeek, t.Xp.GetUserXP(player.UserId));     // 20 + 15
    }

    [Fact]
    public void CompletedActivity_GivesNoXpToStudentMarkedNotAttended()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var player = t.AddUser("Player");
        var a = t.AddActivity(organizer, 24, 4);
        t.AddParticipant(a, player);
        t.Db.ParticipationRequests.Single(r => r.UserId == player.UserId).Attended = false;
        t.Db.SaveChanges();

        t.Xp.AwardCompletionXp(a, notify: false);

        Assert.Equal(0, t.Xp.GetUserXP(player.UserId));
    }

    [Fact]
    public void CompletedActivity_DoesNotGiveXpTwice()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var a = t.AddActivity(organizer, 24, 4);

        t.Xp.AwardCompletionXp(a, notify: false);
        t.Xp.AwardCompletionXp(a, notify: false);

        Assert.Equal(XpRules.OrganizeActivity + XpRules.FirstActivityOfWeek, t.Xp.GetUserXP(organizer.UserId));
    }

    [Fact]
    public void Recommendations_IncludeActivityOfPreferredSport()
    {
        var t = new TestHelper();
        var student = t.AddUser("Student");
        t.Db.SportPreferences.Add(new SportPreference { UserId = student.UserId, SportTypeId = 1 });   // likes basketball
        t.Db.SaveChanges();
        var basketball = t.AddActivity(t.AddUser("Organizer"), 24, 6, sportTypeId: 1);

        var cards = t.Recommendations.GetRecommendedActivities(student.UserId);

        Assert.Contains(cards, c => c.Activity.ActivityId == basketball.ActivityId && c.Reason == "Matches your preferences");
    }

    [Fact]
    public void Recommendations_SkipActivityWithTooFewPoints()
    {
        var t = new TestHelper();
        var student = t.AddUser("Student");
        // not a preferred sport, never played, not soon, level does not match → fewer than 3 points
        var tennis = t.AddActivity(t.AddUser("Organizer"), 24 * 10, 6, sportTypeId: 2, level: SkillLevel.Advanced);

        var cards = t.Recommendations.GetRecommendedActivities(student.UserId);

        Assert.DoesNotContain(cards, c => c.Activity.ActivityId == tennis.ActivityId);
    }
}
