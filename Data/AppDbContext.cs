using InPlay.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace InPlay.Data;

/// <summary>
/// Data Access Subsystem (SDD 3.1/3.4): Entity Framework Core + PostgreSQL.
/// Table / column names are snake_case (users, user_id …) via UseSnakeCaseNamingConvention() in Program.cs.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<SportType> SportTypes => Set<SportType>();
    public DbSet<SportPreference> SportPreferences => Set<SportPreference>();
    public DbSet<SportActivity> SportActivities => Set<SportActivity>();
    public DbSet<ParticipationRequest> ParticipationRequests => Set<ParticipationRequest>();
    public DbSet<WaitingListEntry> WaitingList => Set<WaitingListEntry>();
    public DbSet<SportsFacility> SportsFacilities => Set<SportsFacility>();
    public DbSet<FacilityReservation> FacilityReservations => Set<FacilityReservation>();
    public DbSet<Club> Clubs => Set<Club>();
    public DbSet<ClubTrainingSchedule> ClubTrainingSchedules => Set<ClubTrainingSchedule>();
    public DbSet<ClubRepresentativeAuthorization> ClubRepresentativeAuthorizations => Set<ClubRepresentativeAuthorization>();
    public DbSet<Rating> Ratings => Set<Rating>();
    public DbSet<XpRecord> XpRecords => Set<XpRecord>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();

    /// <summary>
    /// Serialises check-then-write operations (capacity, waiting list, double booking) inside this app instance.
    /// Together with the unique indexes below this prevents race conditions (SDD 3.6 – concurrency).
    /// </summary>
    private static readonly object SyncRoot = new();
    public object Sync => SyncRoot;

    protected override void OnModelCreating(ModelBuilder b)
    {
        // ---------------- enums stored as readable text
        b.Entity<User>().Property(x => x.Role).HasMaxLength(20);
        b.Entity<SportActivity>().Property(x => x.SkillLevel).HasConversion<string>().HasMaxLength(20);
        b.Entity<SportActivity>().Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Entity<ParticipationRequest>().Property(x => x.RequestStatus).HasConversion<string>().HasMaxLength(20);
        b.Entity<WaitingListEntry>().Property(x => x.WaitingStatus).HasConversion<string>().HasMaxLength(20);
        b.Entity<SportsFacility>().Property(x => x.AvailabilityStatus).HasConversion<string>().HasMaxLength(20);
        b.Entity<FacilityReservation>().Property(x => x.ReservationStatus).HasConversion<string>().HasMaxLength(20);
        b.Entity<ClubRepresentativeAuthorization>().Property(x => x.AuthorizationStatus).HasConversion<string>().HasMaxLength(20);
        b.Entity<Notification>().Property(x => x.NotificationType).HasConversion<string>().HasMaxLength(40);
        // DayOfWeek stays an int (0 = Sunday … 6 = Saturday, .NET convention)

        // ---------------- 1. users
        b.Entity<User>(e =>
        {
            e.ToTable("users", t => t.HasCheckConstraint("ck_users_role", "role IN ('Student','Admin')"));
            e.HasIndex(x => x.Email).IsUnique();
        });

        // ---------------- 2–3. sport types & preferences
        b.Entity<SportType>(e =>
        {
            e.ToTable("sport_types");
            e.HasIndex(x => x.SportName).IsUnique();
        });
        b.Entity<SportPreference>(e =>
        {
            e.ToTable("sport_preferences");
            e.HasIndex(x => new { x.UserId, x.SportTypeId }).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<SportType>().WithMany().HasForeignKey(x => x.SportTypeId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------------- 4. sport activities
        b.Entity<SportActivity>(e =>
        {
            e.ToTable("sport_activities", t =>
            {
                t.HasCheckConstraint("ck_sport_activities_capacity", "capacity > 0");
                t.HasCheckConstraint("ck_sport_activities_time", "end_time > start_time");
            });
            e.HasIndex(x => new { x.ActivityDate, x.Status });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Club>().WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<SportType>().WithMany().HasForeignKey(x => x.SportTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SportsFacility>().WithMany().HasForeignKey(x => x.FacilityId).OnDelete(DeleteBehavior.SetNull);
        });

        // ---------------- 5. participation requests
        b.Entity<ParticipationRequest>(e =>
        {
            e.ToTable("participation_requests");
            // one active (pending / accepted) request per student per activity
            e.HasIndex(x => new { x.ActivityId, x.UserId }).IsUnique()
                .HasFilter("request_status IN ('Pending','Accepted')")
                .HasDatabaseName("ux_participation_requests_active");
            e.HasOne<SportActivity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------------- 6. waiting list
        b.Entity<WaitingListEntry>(e =>
        {
            e.ToTable("waiting_list");
            e.HasIndex(x => new { x.ActivityId, x.UserId }).IsUnique()
                .HasFilter("waiting_status = 'Waiting'")
                .HasDatabaseName("ux_waiting_list_active");
            e.HasOne<SportActivity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------------- 7. sports facilities
        b.Entity<SportsFacility>(e =>
        {
            e.ToTable("sports_facilities", t =>
            {
                t.HasCheckConstraint("ck_sports_facilities_hours", "close_time > open_time");
                t.HasCheckConstraint("ck_sports_facilities_slot", "slot_minutes BETWEEN 15 AND 240");
                t.HasCheckConstraint("ck_sports_facilities_capacity", "capacity >= 1");
                t.HasCheckConstraint("ck_sports_facilities_open_days", "open_days BETWEEN 1 AND 127"); // at least one day
            });
            e.Property(x => x.OpenDays).HasDefaultValue(SportsFacility.AllDays);
            e.HasIndex(x => x.FacilityName).IsUnique();
            e.HasOne<SportType>().WithMany().HasForeignKey(x => x.SportTypeId).OnDelete(DeleteBehavior.SetNull);
        });

        // ---------------- 8. facility reservations
        b.Entity<FacilityReservation>(e =>
        {
            e.ToTable("facility_reservations", t => t.HasCheckConstraint("ck_facility_reservations_time", "end_time > start_time"));
            e.HasIndex(x => new { x.FacilityId, x.ReservationDate });
            e.HasIndex(x => x.ActivityId);
            e.HasOne<SportsFacility>().WithMany().HasForeignKey(x => x.FacilityId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SportActivity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.SetNull);
        });

        // ---------------- 9–10. clubs & training schedules
        b.Entity<Club>(e =>
        {
            e.ToTable("clubs");
            // the same name may exist once per category (e.g. "Basketball Team" · Men and · Women)
            e.HasIndex(x => new { x.ClubName, x.Category }).IsUnique();
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.IsActive).HasDefaultValue(true);
            e.HasOne<SportType>().WithMany().HasForeignKey(x => x.SportTypeId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<ClubTrainingSchedule>(e =>
        {
            e.ToTable("club_training_schedules", t =>
            {
                t.HasCheckConstraint("ck_club_training_schedules_time", "end_time > start_time");
                t.HasCheckConstraint("ck_club_training_schedules_dates", "effective_end_date >= effective_start_date");
                t.HasCheckConstraint("ck_club_training_schedules_day", "day_of_week BETWEEN 0 AND 6");
            });
            e.HasIndex(x => new { x.FacilityId, x.DayOfWeek });
            e.HasOne<Club>().WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<SportsFacility>().WithMany().HasForeignKey(x => x.FacilityId).OnDelete(DeleteBehavior.Cascade);
        });

        // ---------------- 11. club representative authorizations
        b.Entity<ClubRepresentativeAuthorization>(e =>
        {
            e.ToTable("club_representative_authorizations");
            e.HasIndex(x => new { x.ClubId, x.UserId }).IsUnique()
                .HasFilter("authorization_status IN ('Pending','Approved')")
                .HasDatabaseName("ux_club_rep_active");
            e.HasOne<Club>().WithMany().HasForeignKey(x => x.ClubId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedBy).OnDelete(DeleteBehavior.SetNull);
        });

        // ---------------- 12. ratings
        b.Entity<Rating>(e =>
        {
            e.ToTable("ratings", t =>
            {
                t.HasCheckConstraint("ck_ratings_score", "rating_score BETWEEN 1 AND 5");
                t.HasCheckConstraint("ck_ratings_not_self", "reviewer_id <> reviewed_user_id");
            });
            e.HasIndex(x => new { x.ActivityId, x.ReviewerId, x.ReviewedUserId }).IsUnique();
            e.HasIndex(x => x.ReviewedUserId);
            e.HasOne<SportActivity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewedUserId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------------- 13. XP records
        b.Entity<XpRecord>(e =>
        {
            e.ToTable("xp_records");
            e.HasIndex(x => new { x.UserId, x.EarnedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<SportActivity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.SetNull);
        });

        // ---------------- 14. notifications
        b.Entity<Notification>(e =>
        {
            e.ToTable("notifications");
            e.HasIndex(x => new { x.UserId, x.IsRead });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // ---------------- 15. activity logs
        b.Entity<ActivityLog>(e =>
        {
            e.ToTable("activity_logs");
            e.HasIndex(x => x.CreatedAt);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
