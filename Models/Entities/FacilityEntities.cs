using System.ComponentModel.DataAnnotations;

namespace InPlay.Models.Entities;

/// <summary>SDD 3.4 – 7. Sports Facility (+ extra columns used by the reservation grid)</summary>
public class SportsFacility
{
    [Key] public int FacilityId { get; set; }
    [MaxLength(100)] public string FacilityName { get; set; } = "";
    [MaxLength(120)] public string Location { get; set; } = "";
    [MaxLength(300)] public string? Description { get; set; }
    public FacilityStatus AvailabilityStatus { get; set; } = FacilityStatus.Active;
    // extra columns
    public int? SportTypeId { get; set; }
    public TimeOnly OpenTime { get; set; } = new(9, 0);
    public TimeOnly CloseTime { get; set; } = new(19, 0);

    /// <summary>
    /// Days the facility is open, stored as one number: bit n = DayOfWeek n (0 = Sunday … 6 = Saturday).
    /// 127 = every day, 62 = Monday–Friday. Opening hours are the same on every open day.
    /// </summary>
    public int OpenDays { get; set; } = AllDays;
    public const int AllDays = 127;

    public bool IsOpenOn(DayOfWeek day) => (OpenDays & (1 << (int)day)) != 0;

    public static int ToOpenDays(IEnumerable<DayOfWeek> days) => days.Distinct().Sum(d => 1 << (int)d);

    /// <summary>Open days in Monday-first order.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public List<DayOfWeek> OpenDayList => WeekMondayFirst.Where(IsOpenOn).ToList();

    public static readonly DayOfWeek[] WeekMondayFirst =
        { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };

    /// <summary>Short text for lists: "Every day", "Mon–Fri", "Mon, Wed, Fri" …</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string OpenDaysLabel => DaysLabel(OpenDays);

    public static string DaysLabel(int openDays)
    {
        if (openDays == AllDays) return "Every day";
        var open = WeekMondayFirst.Select(d => (openDays & (1 << (int)d)) != 0).ToArray();
        var parts = new List<string>();
        for (int i = 0; i < 7; i++)
        {
            if (!open[i]) continue;
            int j = i;
            while (j + 1 < 7 && open[j + 1]) j++;
            string Abbr(int k) => WeekMondayFirst[k].ToString()[..3];
            if (j - i >= 2) parts.Add($"{Abbr(i)}–{Abbr(j)}");            // 3+ days in a row → range
            else for (int k = i; k <= j; k++) parts.Add(Abbr(k));
            i = j;
        }
        return parts.Count == 0 ? "Closed" : string.Join(", ", parts);
    }
    public int SlotMinutes { get; set; } = 60;
    /// <summary>Shared facilities (e.g. gym) allow several bookings per slot up to Capacity.</summary>
    public bool IsShared { get; set; }
    public int Capacity { get; set; } = 1;
}

/// <summary>SDD 3.4 – 8. Facility Reservation</summary>
public class FacilityReservation
{
    [Key] public int ReservationId { get; set; }
    public int FacilityId { get; set; }
    public int UserId { get; set; }
    public DateOnly ReservationDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public ReservationStatus ReservationStatus { get; set; } = ReservationStatus.Confirmed;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Extra column: set when the booking was made automatically for an activity.</summary>
    public int? ActivityId { get; set; }
    /// <summary>Extra column: when the "your booking is coming up" notification was sent (null = not yet).</summary>
    public DateTime? ReminderSentAt { get; set; }

    public DateTime StartsAt => ReservationDate.ToDateTime(StartTime);
}

/// <summary>SDD 3.4 – 9. Club</summary>
public class Club
{
    [Key] public int ClubId { get; set; }
    [MaxLength(100)] public string ClubName { get; set; } = "";
    [MaxLength(300)] public string? Description { get; set; }

    // extra columns for club management (Admin → Clubs)
    public int? SportTypeId { get; set; }                               // e.g. Flag Football
    public ClubCategory Category { get; set; } = ClubCategory.Mixed;    // Men / Women / Mixed team
    public bool IsActive { get; set; } = true;                          // inactive clubs are hidden from new trainings / applications

    /// <summary>Name shown everywhere in the app, e.g. "Flag Football Team · Women".</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string DisplayName => Category == ClubCategory.Mixed ? ClubName : $"{ClubName} · {Category}";
}

/// <summary>SDD 3.4 – 10. Club Training Schedule (one row per weekday)</summary>
public class ClubTrainingSchedule
{
    [Key] public int TrainingId { get; set; }
    public int ClubId { get; set; }
    public int FacilityId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public DateOnly EffectiveStartDate { get; set; }
    public DateOnly EffectiveEndDate { get; set; }

    public bool AppliesTo(DateOnly date) =>
        date.DayOfWeek == DayOfWeek && date >= EffectiveStartDate && date <= EffectiveEndDate;
}

/// <summary>SDD 3.4 – 11. Club Representative Authorization</summary>
public class ClubRepresentativeAuthorization
{
    [Key] public int AuthorizationId { get; set; }
    public int ClubId { get; set; }
    public int UserId { get; set; }
    /// <summary>Extra column: President / Vice President / Team Captain.</summary>
    [MaxLength(40)] public string ClubRole { get; set; } = "";
    /// <summary>Extra column: note to the Sports Office (max 300).</summary>
    [MaxLength(300)] public string? Note { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public int? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public AuthorizationStatus AuthorizationStatus { get; set; } = AuthorizationStatus.Pending;
}
