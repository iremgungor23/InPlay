using InPlay.Data;
using InPlay.Models.Entities;
using InPlay.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InPlay.Tests;

/// <summary>
/// Builds the real InPlay services on top of an in-memory database,
/// so every test starts with a fresh, empty database.
/// </summary>
public class TestHelper
{
    public AppDbContext Db { get; }
    public AuthService Auth { get; }
    public PolicyService Policy { get; }
    public ParticipationService Participation { get; }
    public ReservationService Reservations { get; }
    public RatingXpService Xp { get; }
    public ActivityService Activities { get; }
    public RecommendationService Recommendations { get; }

    public TestHelper()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("InPlayTest_" + Guid.NewGuid())
            .Options;
        Db = new AppDbContext(options);

        var opt = Options.Create(new InPlayOptions());
        var log = new ActivityLogService(Db);
        var notify = new NotificationService(Db);
        Policy = new PolicyService(Db, opt);
        Auth = new AuthService(Db, new PasswordHasher<User>(), new EphemeralDataProtectionProvider(), opt, log);
        Participation = new ParticipationService(Db, notify, Policy, log);
        Reservations = new ReservationService(Db, log, notify, Policy);
        Xp = new RatingXpService(Db, notify);
        var clubs = new ClubRepService(Db, notify, log);
        Activities = new ActivityService(Db, Participation, Xp, clubs, Reservations, Policy, notify, log);
        Recommendations = new RecommendationService(Db, Activities, Participation);

        Db.SportTypes.AddRange(
            new SportType { SportTypeId = 1, SportName = "Basketball" },
            new SportType { SportTypeId = 2, SportName = "Tennis" },
            new SportType { SportTypeId = 3, SportName = "Other" });
        Db.SaveChanges();
    }

    public User AddUser(string name, bool verified = true)
    {
        var u = new User { FullName = name, Email = name.ToLower().Replace(" ", ".") + "@isik.edu.tr", EmailVerified = verified, Role = Roles.Student };
        Db.Users.Add(u);
        Db.SaveChanges();
        return u;
    }

    /// <summary>An open activity that starts the given number of hours from now (organizer is already a participant).</summary>
    public SportActivity AddActivity(User organizer, double hoursFromNow, int capacity, int sportTypeId = 1,
        SkillLevel level = SkillLevel.Intermediate)
    {
        var start = DateTime.Now.AddHours(hoursFromNow);
        var a = new SportActivity
        {
            CreatorId = organizer.UserId, SportTypeId = sportTypeId, Title = "Test activity",
            ActivityDate = DateOnly.FromDateTime(start), StartTime = TimeOnly.FromDateTime(start),
            EndTime = TimeOnly.FromDateTime(start).AddMinutes(60),
            Location = "Off campus", IsOffCampus = true, Capacity = capacity, SkillLevel = level
        };
        Db.SportActivities.Add(a);
        Db.SaveChanges();
        AddParticipant(a, organizer);
        return a;
    }

    public void AddParticipant(SportActivity a, User u)
    {
        Db.ParticipationRequests.Add(new ParticipationRequest { ActivityId = a.ActivityId, UserId = u.UserId, RequestStatus = RequestStatus.Accepted });
        Db.SaveChanges();
    }

    public SportsFacility AddFacility(bool shared = false, int capacity = 1, int slotMinutes = 60)
    {
        var f = new SportsFacility
        {
            FacilityName = "Facility " + Guid.NewGuid().ToString()[..4], Location = "Campus",
            OpenTime = new TimeOnly(9, 0), CloseTime = new TimeOnly(19, 0),
            SlotMinutes = slotMinutes, IsShared = shared, Capacity = capacity
        };
        Db.SportsFacilities.Add(f);
        Db.SaveChanges();
        return f;
    }

    /// <summary>Gives the user a facility no-show yesterday, so they are restricted for 14 days.</summary>
    public void GiveNoShow(User u, SportsFacility f)
    {
        Db.FacilityReservations.Add(new FacilityReservation
        {
            FacilityId = f.FacilityId, UserId = u.UserId,
            ReservationDate = DateOnly.FromDateTime(DateTime.Today.AddDays(-1)),
            StartTime = new TimeOnly(10, 0), EndTime = new TimeOnly(11, 0),
            ReservationStatus = ReservationStatus.NoShow
        });
        Db.SaveChanges();
    }

    public static DateOnly InDays(int days) => DateOnly.FromDateTime(DateTime.Today.AddDays(days));
}
