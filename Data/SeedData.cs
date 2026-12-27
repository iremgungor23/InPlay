using InPlay.Models.Entities;
using Microsoft.AspNetCore.Identity;

namespace InPlay.Data;

/// <summary>
/// Demo data that mirrors the Figma screens. Dates are relative to the day the database is seeded.
/// Runs only when the database is empty and "InPlay:SeedDemoData" is true (see Program.cs).
/// </summary>
/// <summary>
/// Data every installation needs, even with an empty database:
/// the admin account (students can only register as students),
/// the sport types used in all dropdowns and the starting list of university clubs.
/// Idempotent – adds only what is missing. Clubs are added only when the table is empty,
/// after that the admin manages them on Admin → Clubs (renamed / removed clubs are not re-created).
/// </summary>
public static class EssentialData
{
    public static readonly string[] SportTypes = { "Basketball", "Football", "Tennis", "Volleyball", "Fitness", "American Football",
        "Running", "Flag Football", "Table Tennis", "Beach Volleyball", "Badminton", "Padel",
        "Swimming", "Cycling", "Hiking", "Yoga", "Other" };

    // (club name, sport type)
    public static readonly (string Club, string Sport)[] Clubs = {
        ("Basketball Club", "Basketball"), ("Tennis Club", "Tennis"), ("Volleyball Team", "Volleyball"),
        ("Football Team", "Football"), ("Running Club", "Running"), ("Table Tennis Club", "Table Tennis") };

    public static void Ensure(AppDbContext db, IConfiguration config)
    {
        var existingSports = db.SportTypes.Select(s => s.SportName).ToHashSet();
        foreach (var s in SportTypes.Where(s => !existingSports.Contains(s))) db.SportTypes.Add(new SportType { SportName = s });

        db.SaveChanges(); // sport types need their ids before the clubs refer to them

        if (!db.Clubs.Any())
            foreach (var (club, sport) in Clubs)
                db.Clubs.Add(new Club { ClubName = club, SportTypeId = db.SportTypes.FirstOrDefault(s => s.SportName == sport)?.SportTypeId });

        if (!db.Users.Any(u => u.Role == Roles.Admin))
        {
            var admin = new User
            {
                FullName = config["InPlay:Admin:FullName"] ?? "Administrator",
                Email = (config["InPlay:Admin:Email"] ?? "admin@isik.edu.tr").Trim().ToLowerInvariant(),
                Role = Roles.Admin,
                EmailVerified = true
            };
            admin.PasswordHash = new PasswordHasher<User>().HashPassword(admin, config["InPlay:Admin:Password"] ?? "InPlay!2026");
            db.Users.Add(admin);
        }

        // no pre-registered student: students register themselves with their @isik.edu.tr address (6-digit code)
        db.SaveChanges();
    }
}

public static class SeedData
{
    public const string DemoStudentPassword = "Inplay123";
    public const string DemoAdminPassword = "InPlay!2026";

    public static void Populate(AppDbContext db)
    {
        var hasher = new PasswordHasher<User>();
        var today = DateOnly.FromDateTime(DateTime.Today);
        DateTime now = DateTime.UtcNow;

        // sport types, clubs and the admin account already exist (EssentialData.Ensure runs first)
        int Sport(string name) => db.SportTypes.First(s => s.SportName == name).SportTypeId;

        // ---------- Users
        (string name, string email)[] students =
        {
            ("İrem Güngör", "irem.gungor"), ("Selin İpek Koca", "selin.koca"), ("Ahmet Yılmaz", "ahmet.yilmaz"),
            ("Mert Kaya", "mert.kaya"), ("Zeynep Aydın", "zeynep.aydin"), ("Ece Demir", "ece.demir"),
            ("Burak Çelik", "burak.celik"), ("Can Öztürk", "can.ozturk"), ("Deniz Arslan", "deniz.arslan")
        };
        foreach (var (name, email) in students)
        {
            if (db.Users.Any(x => x.Email == email + "@isik.edu.tr")) continue;
            var u = new User { FullName = name, Email = email + "@isik.edu.tr", Role = Roles.Student, EmailVerified = true, CreatedAt = now.AddDays(-90) };
            u.PasswordHash = hasher.HashPassword(u, DemoStudentPassword);
            db.Users.Add(u);
        }
        db.SaveChanges();
        var admin = db.Users.First(u => u.Role == Roles.Admin);
        int U(string emailPrefix) => db.Users.First(u => u.Email.StartsWith(emailPrefix + "@")).UserId;
        int irem = U("irem.gungor"), selin = U("selin.koca"), ahmet = U("ahmet.yilmaz"), mert = U("mert.kaya"),
            zeynep = U("zeynep.aydin"), ece = U("ece.demir"), burak = U("burak.celik"), can = U("can.ozturk"), deniz = U("deniz.arslan");

        void Prefs(int user, params string[] names) { foreach (var n in names) db.SportPreferences.Add(new SportPreference { UserId = user, SportTypeId = Sport(n) }); }
        Prefs(irem, "Basketball", "Tennis", "Volleyball");
        Prefs(selin, "Basketball", "Volleyball", "Running");
        Prefs(ahmet, "Basketball", "Football");
        Prefs(mert, "Football", "Volleyball");
        Prefs(zeynep, "Tennis", "Badminton");
        Prefs(ece, "Basketball", "Running");
        Prefs(burak, "Basketball");
        Prefs(can, "Basketball", "Football", "Table Tennis");
        Prefs(deniz, "Football");

        int ClubOf(string n) => db.Clubs.First(c => c.ClubName == n).ClubId;

        // ---------- Facilities
        db.SportsFacilities.AddRange(new[]
        {
            new SportsFacility { FacilityName = "Tennis Court 1", Location = "Campus", Description = "Outdoor · Hard court", SportTypeId = Sport("Tennis"), OpenTime = new(9,0), CloseTime = new(19,0) },
            new SportsFacility { FacilityName = "Tennis Court 2", Location = "Campus", Description = "Outdoor · Hard court", SportTypeId = Sport("Tennis"), OpenTime = new(9,0), CloseTime = new(19,0) },
            new SportsFacility { FacilityName = "Indoor Sports Hall", Location = "Campus", Description = "Basketball · Volleyball", SportTypeId = Sport("Basketball"), OpenTime = new(8,0), CloseTime = new(22,0) },
            new SportsFacility { FacilityName = "Football Field", Location = "Campus", Description = "Astroturf · 7v7", SportTypeId = Sport("Football"), OpenTime = new(9,0), CloseTime = new(21,0) },
            new SportsFacility { FacilityName = "Table Tennis Room", Location = "Campus", Description = "4 tables", SportTypeId = Sport("Table Tennis"), OpenTime = new(10,0), CloseTime = new(20,0), AvailabilityStatus = FacilityStatus.Maintenance },
            new SportsFacility { FacilityName = "Fitness Center", Location = "Campus", Description = "Gym · up to 20 people", SportTypeId = Sport("Fitness"), OpenTime = new(7,0), CloseTime = new(23,0), IsShared = true, Capacity = 20 },
        });
        db.SaveChanges();
        int Fac(string n) => db.SportsFacilities.First(f => f.FacilityName == n).FacilityId;
        int court1 = Fac("Tennis Court 1"), court2 = Fac("Tennis Court 2"), hall = Fac("Indoor Sports Hall"),
            field = Fac("Football Field"), ttRoom = Fac("Table Tennis Room"), gym = Fac("Fitness Center");

        // ---------- Club training schedules
        var effFrom = today.AddDays(-60); var until = today.AddDays(120);
        void Training(string club, int fac, DayOfWeek d, int sh, int sm, int eh, int em) =>
            db.ClubTrainingSchedules.Add(new ClubTrainingSchedule { ClubId = ClubOf(club), FacilityId = fac, DayOfWeek = d, StartTime = new(sh, sm), EndTime = new(eh, em), EffectiveStartDate = effFrom, EffectiveEndDate = until });
        Training("Table Tennis Club", ttRoom, DayOfWeek.Monday, 12, 0, 13, 30);
        Training("Basketball Club", hall, DayOfWeek.Monday, 17, 0, 19, 0);
        Training("Tennis Club", court1, DayOfWeek.Tuesday, 16, 0, 18, 0);
        Training("Volleyball Team", hall, DayOfWeek.Wednesday, 18, 0, 20, 0);
        Training("Tennis Club", court1, DayOfWeek.Thursday, 16, 0, 18, 0);
        Training("Basketball Club", hall, DayOfWeek.Thursday, 17, 0, 19, 0);
        Training("Football Team", field, DayOfWeek.Friday, 16, 0, 18, 0);
        db.SaveChanges();

        // ---------- Club representative authorizations
        void Auth(int user, string club, string role, AuthorizationStatus st, int daysAgo, string? note = null) =>
            db.ClubRepresentativeAuthorizations.Add(new ClubRepresentativeAuthorization
            {
                UserId = user, ClubId = ClubOf(club), ClubRole = role, Note = note, AuthorizationStatus = st,
                RequestedAt = now.AddDays(-daysAgo),
                ReviewedAt = st == AuthorizationStatus.Pending ? null : now.AddDays(-daysAgo + 2),
                ReviewedBy = st == AuthorizationStatus.Pending ? null : admin.UserId
            });
        Auth(irem, "Basketball Club", "Team Captain", AuthorizationStatus.Approved, 50);
        Auth(selin, "Volleyball Team", "President", AuthorizationStatus.Approved, 40);
        Auth(ece, "Running Club", "President", AuthorizationStatus.Approved, 10);
        Auth(mert, "Volleyball Team", "Team Captain", AuthorizationStatus.Rejected, 6);
        Auth(burak, "Basketball Club", "President", AuthorizationStatus.Pending, 4,
            "I'm the current president of the Basketball Club (2026–27). I'd like to post our open practices and friendly matches on InPlay so students outside the club can join.");
        Auth(zeynep, "Tennis Club", "Team Captain", AuthorizationStatus.Pending, 4);
        Auth(deniz, "Football Team", "Team Captain", AuthorizationStatus.Pending, 4);
        db.SaveChanges();

        // ---------- Activities
        SportActivity Act(int creator, string sport, string title, int dayOffset, int sh, int sm, int durMin, string location,
            int? facility, int cap, SkillLevel lvl, bool off = false, int? club = null, string? desc = null, ActivityStatus st = ActivityStatus.Open)
        {
            var start = new TimeOnly(sh, sm);
            var a = new SportActivity
            {
                CreatorId = creator, SportTypeId = Sport(sport), Title = title, ActivityDate = today.AddDays(dayOffset),
                StartTime = start, EndTime = start.AddMinutes(durMin), Location = location, FacilityId = facility,
                IsOffCampus = off, Capacity = cap, SkillLevel = lvl, ClubId = club, Description = desc, Status = st,
                CreatedAt = now.AddDays(Math.Min(dayOffset, 0) - 5)
            };
            db.SportActivities.Add(a);
            db.SaveChanges();
            return a;
        }
        void Accept(SportActivity a, params int[] users)
        {
            foreach (var u in users)
                db.ParticipationRequests.Add(new ParticipationRequest { ActivityId = a.ActivityId, UserId = u, RequestStatus = RequestStatus.Accepted, RequestedAt = a.CreatedAt, ReviewedAt = a.CreatedAt });
        }
        void Pending(SportActivity a, int hoursAgo, params int[] users)
        {
            foreach (var u in users)
                db.ParticipationRequests.Add(new ParticipationRequest { ActivityId = a.ActivityId, UserId = u, RequestStatus = RequestStatus.Pending, RequestedAt = now.AddHours(-hoursAgo) });
        }
        void Wait(SportActivity a, params int[] users)
        {
            int pos = 1;
            foreach (var u in users)
                db.WaitingList.Add(new WaitingListEntry { ActivityId = a.ActivityId, UserId = u, Position = pos++, JoinedAt = now.AddHours(-10 + pos) });
        }

        var pickup = Act(irem, "Basketball", "3v3 Evening Pickup", 1, 18, 30, 90, "Indoor Sports Hall", hall, 6, SkillLevel.Intermediate,
            desc: "Casual 3v3 after classes. Bring a light and a dark shirt.");
        Accept(pickup, irem, ahmet, selin, mert); Pending(pickup, 2, can, ece, burak);

        var hoops = Act(ahmet, "Basketball", "After-Class Hoops", 2, 17, 0, 90, "Indoor Sports Hall", hall, 6, SkillLevel.Intermediate,
            desc: "Half-court games, teams rotate every 10 minutes.");
        Accept(hoops, ahmet, zeynep, ece, deniz);

        var doubles = Act(zeynep, "Tennis", "Doubles – Beginners Welcome", 3, 10, 0, 90, "Tennis Court 2", court2, 4, SkillLevel.Beginner,
            desc: "Relaxed doubles. Rackets available if you don't have one.");
        Accept(doubles, zeynep, ece, can); Pending(doubles, 20, irem);

        var football = Act(mert, "Football", "Sunday Football", 4, 11, 0, 90, "Football Field (Astroturf)", field, 7, SkillLevel.AllLevels,
            desc: "Friendly match every Sunday. Bring indoor-safe studs and a dark & light shirt so we can split teams. We'll stay for a quick penalty shoot-out after the game if there's time!");
        Accept(football, mert, ahmet, selin, ece, zeynep, can, deniz); Wait(football, burak, irem);

        var run = Act(ece, "Running", "Morning 5K Around Campus", 2, 7, 30, 60, "Main Gate", null, 15, SkillLevel.AllLevels, off: true, club: ClubOf("Running Club"),
            desc: "Easy-pace 5K loop starting from the main gate.");
        Accept(run, ece, selin, deniz);

        var volley = Act(selin, "Volleyball", "Volleyball Club Friendly", 3, 14, 0, 120, "Indoor Sports Hall", hall, 12, SkillLevel.Intermediate, club: ClubOf("Volleyball Team"),
            desc: "Friendly match with the Volleyball Team. Everyone gets court time.");
        Accept(volley, selin, irem, zeynep, ece, ahmet);

        var pingpong = Act(can, "Table Tennis", "Ping Pong Tournament", 5, 16, 0, 120, "Table Tennis Room", ttRoom, 8, SkillLevel.AllLevels,
            desc: "Group stage + knockout. Paddles provided.");
        Accept(pingpong, can, irem, deniz, mert);

        var halisaha = Act(deniz, "Football", "Halı Saha – Kadıköy", 6, 21, 0, 90, "Kadıköy", null, 10, SkillLevel.Intermediate, off: true,
            desc: "We split the pitch fee at the venue.");
        Accept(halisaha, deniz, mert, ahmet);

        var shooting = Act(selin, "Basketball", "Shooting Practice", 7, 12, 30, 60, "Indoor Sports Hall", hall, 5, SkillLevel.Beginner,
            desc: "Form shooting drills, good for beginners.");
        Accept(shooting, selin, burak);

        var openPractice = Act(burak, "Basketball", "Basketball Open Practice", 4, 15, 0, 120, "Indoor Sports Hall", hall, 4, SkillLevel.Advanced,
            desc: "Fast-paced full-court practice.");
        Accept(openPractice, burak, ahmet, deniz, mert); Wait(openPractice, can);

        // Completed
        var mix = Act(selin, "Volleyball", "Volleyball Mix", -3, 17, 0, 90, "Indoor Sports Hall", hall, 10, SkillLevel.AllLevels, st: ActivityStatus.Completed);
        Accept(mix, selin, irem, ahmet, ece, zeynep);
        var lunch = Act(ahmet, "Basketball", "Lunch Break 2v2", -7, 12, 30, 60, "Indoor Sports Hall", hall, 4, SkillLevel.AllLevels, st: ActivityStatus.Completed);
        Accept(lunch, ahmet, irem, selin, mert);
        var singles = Act(zeynep, "Tennis", "Singles Practice", -10, 10, 0, 60, "Tennis Court 1", court1, 2, SkillLevel.Beginner, st: ActivityStatus.Completed);
        Accept(singles, zeynep, irem);
        var fiveK = Act(ece, "Running", "Morning 5K", -14, 7, 30, 60, "Main Gate", null, 15, SkillLevel.AllLevels, off: true, st: ActivityStatus.Completed);
        Accept(fiveK, ece, irem, selin, ahmet, mert, zeynep, can);
        // organized by İrem two days ago → she can take attendance (My Activities › Completed)
        var morningHoops = Act(irem, "Basketball", "Morning Hoops", -2, 9, 0, 60, "Indoor Sports Hall", hall, 6, SkillLevel.AllLevels, st: ActivityStatus.Completed);
        Accept(morningHoops, irem, ahmet, mert, can);
        db.SaveChanges();

        // XP for completed activities (+20 participants, +30 organizer)
        foreach (var a in new[] { mix, lunch, singles, fiveK, morningHoops })
        {
            var earned = a.EndsAt.ToUniversalTime();
            foreach (var p in db.ParticipationRequests.Where(r => r.ActivityId == a.ActivityId && r.RequestStatus == RequestStatus.Accepted).ToList())
            {
                bool org = p.UserId == a.CreatorId;
                db.XpRecords.Add(new XpRecord { UserId = p.UserId, ActivityId = a.ActivityId, Points = org ? 30 : 20, Reason = org ? "Organized activity" : "Completed activity", EarnedAt = earned });
            }
        }

        // Ratings (İrem has not rated "Volleyball Mix" yet)
        void Rate(SportActivity a, int reviewer, int reviewed, int score) =>
            db.Ratings.Add(new Rating { ActivityId = a.ActivityId, ReviewerId = reviewer, ReviewedUserId = reviewed, RatingScore = score, CreatedAt = a.EndsAt.ToUniversalTime().AddHours(3) });
        Rate(lunch, irem, ahmet, 5); Rate(lunch, irem, selin, 5); Rate(lunch, irem, mert, 4);
        Rate(singles, irem, zeynep, 5);
        foreach (var x in new[] { ece, selin, ahmet, mert, zeynep, can }) Rate(fiveK, irem, x, x == can ? 4 : 5);
        Rate(lunch, ahmet, irem, 5); Rate(lunch, selin, irem, 5); Rate(lunch, mert, irem, 4);
        Rate(singles, zeynep, irem, 5); Rate(fiveK, ece, irem, 5); Rate(fiveK, can, irem, 5);
        Rate(mix, selin, irem, 5); Rate(mix, ahmet, irem, 4);
        Rate(fiveK, selin, ece, 5); Rate(fiveK, ahmet, mert, 4); Rate(lunch, selin, ahmet, 5); Rate(fiveK, zeynep, can, 4);
        db.SaveChanges();

        // Earlier XP so the leaderboard looks like the design
        (int user, int total)[] targets = { (selin, 3480), (ahmet, 3120), (mert, 2950), (zeynep, 2610), (ece, 2400), (burak, 2180), (can, 1960), (deniz, 1480), (irem, 1240) };
        foreach (var (user, total) in targets)
        {
            int have = db.XpRecords.Where(x => x.UserId == user).Sum(x => x.Points);
            int rest = total - have;
            // part this month, part earlier this semester
            int thisMonth = rest / 3;
            db.XpRecords.Add(new XpRecord { UserId = user, Points = thisMonth, Reason = "Earlier activities", EarnedAt = now.AddDays(-Math.Min(today.Day - 1, 12)) });
            db.XpRecords.Add(new XpRecord { UserId = user, Points = rest - thisMonth, Reason = "Earlier activities", EarnedAt = now.AddDays(-70) });
        }
        db.SaveChanges();

        // ---------- Reservations
        var slotMinutes = db.SportsFacilities.ToDictionary(x => x.FacilityId, x => x.SlotMinutes);
        void Res(int fac, int user, int dayOffset, int hour, ReservationStatus st = ReservationStatus.Confirmed)
        {
            var s = new TimeOnly(hour, 0);
            db.FacilityReservations.Add(new FacilityReservation { FacilityId = fac, UserId = user, ReservationDate = today.AddDays(dayOffset), StartTime = s, EndTime = s.AddMinutes(slotMinutes[fac]), ReservationStatus = st, CreatedAt = now.AddDays(-2) });
        }
        Res(court1, irem, 1, 17);
        Res(hall, irem, 5, 12);
        Res(court1, irem, -4, 11, ReservationStatus.Attended);
        Res(field, irem, -10, 19, ReservationStatus.Cancelled);
        db.SaveChanges();
        var allTrainings = db.ClubTrainingSchedules.ToList(); // weekday checks are done in C#

        // Facility bookings of open on-campus activities (exclusive facilities only, skip conflicts)
        foreach (var a in db.SportActivities.Where(a => a.Status == ActivityStatus.Open && !a.IsOffCampus && a.FacilityId != null).ToList())
        {
            var f = db.SportsFacilities.First(x => x.FacilityId == a.FacilityId);
            if (f.IsShared) continue;
            bool clash = allTrainings.Any(t => t.FacilityId == f.FacilityId && t.AppliesTo(a.ActivityDate) && t.StartTime < a.EndTime && a.StartTime < t.EndTime)
                || db.FacilityReservations.Any(r => r.FacilityId == f.FacilityId && r.ReservationDate == a.ActivityDate && r.ReservationStatus == ReservationStatus.Confirmed && r.StartTime < a.EndTime && a.StartTime < r.EndTime);
            if (!clash)
            {
                db.FacilityReservations.Add(new FacilityReservation { FacilityId = f.FacilityId, UserId = a.CreatorId, ActivityId = a.ActivityId, ReservationDate = a.ActivityDate, StartTime = a.StartTime, EndTime = a.EndTime, CreatedAt = a.CreatedAt });
                db.SaveChanges();
            }
        }
        db.SaveChanges();

        // Past bookings for the admin "Attendance" page: two to review, one no-show (Deniz is restricted)
        db.FacilityReservations.Add(new FacilityReservation { FacilityId = hall, UserId = selin, ActivityId = mix.ActivityId, ReservationDate = mix.ActivityDate, StartTime = mix.StartTime, EndTime = mix.EndTime, CreatedAt = mix.CreatedAt });
        Res(court2, mert, -1, 15);
        Res(field, deniz, -5, 20, ReservationStatus.NoShow);
        db.SaveChanges();

        // Other students' bookings to fill the weekly grids
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        // filler bookings that already started are marked "Attended" so the admin review list only shows the demo cases
        ReservationStatus PastStatus(int offset, int hour) =>
            today.AddDays(offset).ToDateTime(new TimeOnly(hour, 0)) <= DateTime.Now ? ReservationStatus.Attended : ReservationStatus.Confirmed;
        int[] others = { selin, ahmet, mert, zeynep, ece, burak, can, deniz };
        for (int d = 0; d < 14; d++)
        {
            var date = monday.AddDays(d);
            int offset = date.DayNumber - today.DayNumber;
            foreach (var fac in new[] { court1, court2, field })
            {
                var f = db.SportsFacilities.First(x => x.FacilityId == fac);
                for (int h = f.OpenTime.Hour; h < f.CloseTime.Hour; h++)
                {
                    if ((d * 7 + h + fac) % 4 != 0) continue;
                    var start = new TimeOnly(h, 0);
                    bool training = allTrainings.Any(t => t.FacilityId == fac && t.AppliesTo(date) && t.StartTime < start.AddHours(1) && start < t.EndTime);
                    var slotEnd = start.AddHours(1);
                    bool taken = db.FacilityReservations.Any(r => r.FacilityId == fac && r.ReservationDate == date && r.StartTime < slotEnd && start < r.EndTime && r.ReservationStatus == ReservationStatus.Confirmed);
                    if (!training && !taken) Res(fac, others[(d + h) % others.Length], offset, h, PastStatus(offset, h));
                }
            }
            // Fitness Center: several people per slot
            for (int h = 7; h < 23; h++)
            {
                int count = (d * 5 + h * 3) % 9;
                for (int i = 0; i < count; i++) Res(gym, others[i % others.Length], offset, h, PastStatus(offset, h));
            }
        }
        db.SaveChanges();

        // ---------- Notifications for İrem
        void Note(int user, NotificationType t, string msg, int minutesAgo, bool read, string? link = null) =>
            db.Notifications.Add(new Notification { UserId = user, NotificationType = t, Message = msg, CreatedAt = now.AddMinutes(-minutesAgo), IsRead = read, Link = link });
        Note(irem, NotificationType.JoinRequest, "Can Öztürk wants to join 3v3 Evening Pickup", 5, false, $"/MyActivities?tab=organizing&activityId={pickup.ActivityId}");
        Note(irem, NotificationType.RequestAccepted, "Your request to join Volleyball Club Friendly was accepted", 60, false, $"/Activities/Details/{volley.ActivityId}");
        Note(irem, NotificationType.ReservationReminder, "Reminder: Tennis Court 1 tomorrow at 17:00. Don’t forget — no-shows are restricted for 2 weeks.", 180, false, "/Facilities/MyReservations");
        Note(irem, NotificationType.RateReminder, "Rate your teammates from Volleyball Mix and earn +10 XP", 60 * 24, true, "/MyActivities?tab=completed");
        Note(irem, NotificationType.ParticipantLeft, "Deniz Arslan left 3v3 Evening Pickup", 60 * 48, true);
        Note(irem, NotificationType.ClubRepDecision, "Your club representative application for Basketball Club was approved", 60 * 24 * 48, true, "/Profile");
        db.SaveChanges();
    }
}
