using InPlay.Models.Entities;
using InPlay.Services;

namespace InPlay.Tests;

/// <summary>Join requests, waiting list and the 2-hour rule (Section 3.3.2).</summary>
public class ParticipationServiceTests
{
    [Fact]
    public void TwoHourRule_AllowsChangesMoreThanTwoHoursBefore()
    {
        Assert.True(ParticipationRules.CanRemoveParticipants(DateTime.Now.AddHours(3)));
    }

    [Fact]
    public void TwoHourRule_BlocksChangesInTheLastTwoHours()
    {
        Assert.False(ParticipationRules.CanRemoveParticipants(DateTime.Now.AddHours(1)));
    }

    [Fact]
    public void SendRequest_ToOpenActivity_CreatesPendingRequest()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var student = t.AddUser("Student");
        var a = t.AddActivity(organizer, hoursFromNow: 24, capacity: 4);

        var result = t.Participation.SendParticipationRequest(student.UserId, a.ActivityId);

        Assert.True(result.Succeeded);
        Assert.Equal(UserActivityState.Pending, t.Participation.CheckParticipationStatus(student.UserId, a).state);
    }

    [Fact]
    public void SendRequest_Twice_IsRejected()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var student = t.AddUser("Student");
        var a = t.AddActivity(organizer, 24, 4);
        t.Participation.SendParticipationRequest(student.UserId, a.ActivityId);

        Assert.False(t.Participation.SendParticipationRequest(student.UserId, a.ActivityId).Succeeded);
    }

    [Fact]
    public void SendRequest_ToFullActivity_AddsStudentToWaitingList()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var a = t.AddActivity(organizer, 24, capacity: 2);
        t.AddParticipant(a, t.AddUser("Player"));                 // activity is now full (2/2)
        var student = t.AddUser("Student");

        t.Participation.SendParticipationRequest(student.UserId, a.ActivityId);

        var (state, position) = t.Participation.CheckParticipationStatus(student.UserId, a);
        Assert.Equal(UserActivityState.Waiting, state);
        Assert.Equal(1, position);
    }

    [Fact]
    public void ApproveRequest_AddsStudentAsParticipant()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var student = t.AddUser("Student");
        var a = t.AddActivity(organizer, 24, 4);
        t.Participation.SendParticipationRequest(student.UserId, a.ActivityId);
        var request = t.Db.ParticipationRequests.Single(r => r.UserId == student.UserId);

        Assert.True(t.Participation.ApproveParticipationRequest(organizer.UserId, request.RequestId).Succeeded);
        Assert.Equal(2, t.Participation.AcceptedCount(a.ActivityId));
    }

    [Fact]
    public void Leave_MoreThanTwoHoursBefore_PromotesFirstPersonOnWaitingList()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var player = t.AddUser("Player");
        var waiting = t.AddUser("Waiting");
        var a = t.AddActivity(organizer, 24, capacity: 2);
        t.AddParticipant(a, player);
        t.Participation.SendParticipationRequest(waiting.UserId, a.ActivityId);   // full → waiting list

        Assert.True(t.Participation.LeaveActivity(player.UserId, a.ActivityId).Succeeded);
        Assert.Equal(UserActivityState.Accepted, t.Participation.CheckParticipationStatus(waiting.UserId, a).state);
    }

    [Fact]
    public void Leave_InTheLastTwoHours_IsRejected()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var player = t.AddUser("Player");
        var a = t.AddActivity(organizer, hoursFromNow: 1, capacity: 4);
        t.AddParticipant(a, player);

        Assert.False(t.Participation.LeaveActivity(player.UserId, a.ActivityId).Succeeded);
        Assert.Equal(UserActivityState.Accepted, t.Participation.CheckParticipationStatus(player.UserId, a).state);
    }

    [Fact]
    public void RemoveParticipant_InTheLastTwoHours_IsRejected()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var player = t.AddUser("Player");
        var a = t.AddActivity(organizer, hoursFromNow: 1, capacity: 4);
        t.AddParticipant(a, player);

        Assert.False(t.Participation.RemoveParticipant(organizer.UserId, a.ActivityId, player.UserId).Succeeded);
    }

    [Fact]
    public void SendRequest_WhenStudentIsRestricted_IsRejected()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var student = t.AddUser("Student");
        t.GiveNoShow(student, t.AddFacility());
        var a = t.AddActivity(organizer, 24, 4);

        Assert.False(t.Participation.SendParticipationRequest(student.UserId, a.ActivityId).Succeeded);
    }

    [Fact]
    public void Leave_WhenFirstPersonOnWaitingListIsRestricted_PromotesTheNextPerson()
    {
        var t = new TestHelper();
        var organizer = t.AddUser("Organizer");
        var player = t.AddUser("Player");
        var restricted = t.AddUser("Restricted");
        var next = t.AddUser("Next");
        var a = t.AddActivity(organizer, 24, capacity: 2);
        t.AddParticipant(a, player);
        t.Participation.SendParticipationRequest(restricted.UserId, a.ActivityId);   // waiting #1
        t.Participation.SendParticipationRequest(next.UserId, a.ActivityId);         // waiting #2
        t.GiveNoShow(restricted, t.AddFacility());                                   // #1 gets a no-show afterwards

        var run = Task.Run(() => t.Participation.LeaveActivity(player.UserId, a.ActivityId));
        Assert.True(run.Wait(TimeSpan.FromSeconds(10)), "Updating the waiting list did not finish");

        Assert.Equal(UserActivityState.None, t.Participation.CheckParticipationStatus(restricted.UserId, a).state);
        Assert.Equal(UserActivityState.Accepted, t.Participation.CheckParticipationStatus(next.UserId, a).state);
    }
}
