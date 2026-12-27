using InPlay.Models.Entities;

namespace InPlay.Tests;

/// <summary>Facility reservation rules (Section 3.3.4).</summary>
public class ReservationServiceTests
{
    private static readonly TimeOnly Ten = new(10, 0);

    [Fact]
    public void Reserve_FreeSlot_Succeeds()
    {
        var t = new TestHelper();
        var f = t.AddFacility();
        var student = t.AddUser("Student");
        Assert.True(t.Reservations.CreateReservation(student.UserId, f.FacilityId, TestHelper.InDays(3), Ten).Succeeded);
    }

    [Fact]
    public void Reserve_PastTime_IsRejected()
    {
        var t = new TestHelper();
        var f = t.AddFacility();
        var student = t.AddUser("Student");
        Assert.False(t.Reservations.CreateReservation(student.UserId, f.FacilityId, TestHelper.InDays(-1), Ten).Succeeded);
    }

    [Fact]
    public void Reserve_MoreThanFourWeeksAhead_IsRejected()
    {
        var t = new TestHelper();
        var f = t.AddFacility();
        var student = t.AddUser("Student");
        Assert.False(t.Reservations.CreateReservation(student.UserId, f.FacilityId, TestHelper.InDays(29), Ten).Succeeded);
    }

    [Fact]
    public void Reserve_TakenSlotOfNonSharedFacility_IsRejected()
    {
        var t = new TestHelper();
        var f = t.AddFacility(shared: false);
        var first = t.AddUser("First");
        var second = t.AddUser("Second");
        t.Reservations.CreateReservation(first.UserId, f.FacilityId, TestHelper.InDays(3), Ten);

        Assert.False(t.Reservations.CreateReservation(second.UserId, f.FacilityId, TestHelper.InDays(3), Ten).Succeeded);
    }

    [Fact]
    public void Reserve_SharedFacility_AcceptsBookingsUntilCapacityIsFull()
    {
        var t = new TestHelper();
        var f = t.AddFacility(shared: true, capacity: 2);
        var day = TestHelper.InDays(3);

        Assert.True(t.Reservations.CreateReservation(t.AddUser("A").UserId, f.FacilityId, day, Ten).Succeeded);
        Assert.True(t.Reservations.CreateReservation(t.AddUser("B").UserId, f.FacilityId, day, Ten).Succeeded);
        Assert.False(t.Reservations.CreateReservation(t.AddUser("C").UserId, f.FacilityId, day, Ten).Succeeded);
    }

    [Fact]
    public void Reserve_DuringTeamTraining_IsRejected()
    {
        var t = new TestHelper();
        var f = t.AddFacility();
        var day = TestHelper.InDays(3);
        var club = new Club { ClubName = "Basketball Club" };
        t.Db.Clubs.Add(club);
        t.Db.SaveChanges();
        t.Db.ClubTrainingSchedules.Add(new ClubTrainingSchedule
        {
            ClubId = club.ClubId, FacilityId = f.FacilityId, DayOfWeek = day.DayOfWeek,
            StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(12, 0),
            EffectiveStartDate = TestHelper.InDays(0), EffectiveEndDate = TestHelper.InDays(30)
        });
        t.Db.SaveChanges();

        Assert.False(t.Reservations.CreateReservation(t.AddUser("Student").UserId, f.FacilityId, day, Ten).Succeeded);
    }

    [Fact]
    public void Reserve_OnClosedDay_IsRejected()
    {
        var t = new TestHelper();
        var f = t.AddFacility();
        var day = TestHelper.InDays(3);
        f.OpenDays = SportsFacility.AllDays & ~(1 << (int)day.DayOfWeek);   // closed on that weekday
        t.Db.SaveChanges();

        Assert.False(t.Reservations.CreateReservation(t.AddUser("Student").UserId, f.FacilityId, day, Ten).Succeeded);
    }

    [Fact]
    public void Reserve_FacilityUnderMaintenance_IsRejected()
    {
        var t = new TestHelper();
        var f = t.AddFacility();
        f.AvailabilityStatus = FacilityStatus.Maintenance;
        t.Db.SaveChanges();

        Assert.False(t.Reservations.CreateReservation(t.AddUser("Student").UserId, f.FacilityId, TestHelper.InDays(3), Ten).Succeeded);
    }
}
