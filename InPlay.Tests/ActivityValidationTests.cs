using InPlay.Models.Entities;
using InPlay.Services;
using InPlay.ViewModels;

namespace InPlay.Tests;

/// <summary>Rules for creating an activity (Section 3.3.2).</summary>
public class ActivityValidationTests
{
    private static ActivityForm ValidForm() => new()
    {
        SportTypeId = 1, Title = "Evening basketball",
        Date = TestHelper.InDays(2), StartTime = new TimeOnly(18, 0), DurationMinutes = 90,
        IsOffCampus = true, OffCampusLocation = "Şile Sports Hall", Capacity = 6, SkillLevel = SkillLevel.Intermediate
    };

    [Theory]
    [InlineData(1)]
    [InlineData(101)]
    public void Capacity_OutsideTwoToHundred_IsRejected(int capacity)
    {
        var t = new TestHelper();
        var u = t.AddUser("Organizer");
        var f = ValidForm(); f.Capacity = capacity;
        Assert.True(t.Activities.Validate(u.UserId, f, 0).ContainsKey("Capacity"));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(500)]
    public void Duration_OutsideFifteenToFourHundredEighty_IsRejected(int minutes)
    {
        var t = new TestHelper();
        var u = t.AddUser("Organizer");
        var f = ValidForm(); f.DurationMinutes = minutes;
        Assert.True(t.Activities.Validate(u.UserId, f, 0).ContainsKey("DurationMinutes"));
    }

    [Fact]
    public void PastDate_IsRejected()
    {
        var t = new TestHelper();
        var u = t.AddUser("Organizer");
        var f = ValidForm(); f.Date = TestHelper.InDays(-1);
        Assert.True(t.Activities.Validate(u.UserId, f, 0).ContainsKey("Date"));
    }

    [Fact]
    public void OtherSport_WithoutSportName_IsRejected()
    {
        var t = new TestHelper();
        var u = t.AddUser("Organizer");
        var f = ValidForm(); f.SportTypeId = 3; f.CustomSportName = "";
        Assert.True(t.Activities.Validate(u.UserId, f, 0).ContainsKey("CustomSportName"));
    }

    [Fact]
    public void Capacity_BelowCurrentParticipants_IsRejectedWhenEditing()
    {
        var t = new TestHelper();
        var u = t.AddUser("Organizer");
        var f = ValidForm(); f.Capacity = 4;
        Assert.True(t.Activities.Validate(u.UserId, f, currentParticipants: 5).ContainsKey("Capacity"));
    }

    [Fact]
    public void CreateActivity_WithValidData_AddsOrganizerAsParticipant()
    {
        var t = new TestHelper();
        var u = t.AddUser("Organizer");
        var (result, errors) = t.Activities.CreateActivity(u.UserId, ValidForm());
        Assert.True(result.Succeeded);
        Assert.Empty(errors);
        Assert.Equal(1, t.Participation.AcceptedCount(result.Id!.Value));
    }

    [Fact]
    public void CreateActivity_AtNonSharedCampusFacility_CreatesReservationAutomatically()
    {
        var t = new TestHelper();
        var u = t.AddUser("Organizer");
        var facility = t.AddFacility(shared: false);
        var f = ValidForm(); f.IsOffCampus = false; f.FacilityId = facility.FacilityId;
        f.StartTime = new TimeOnly(10, 0); f.DurationMinutes = 60;

        var (result, _) = t.Activities.CreateActivity(u.UserId, f);
        Assert.True(result.Succeeded);
        Assert.Contains(t.Db.FacilityReservations, r => r.ActivityId == result.Id && r.FacilityId == facility.FacilityId);
    }

    [Fact]
    public void CreateActivity_WhenStudentIsRestricted_IsRejected()
    {
        var t = new TestHelper();
        var u = t.AddUser("Organizer");
        t.GiveNoShow(u, t.AddFacility());
        var (result, _) = t.Activities.CreateActivity(u.UserId, ValidForm());
        Assert.False(result.Succeeded);
    }
}
