using System.ComponentModel.DataAnnotations;

namespace InPlay.Models.Entities;

/// <summary>SDD 3.4 – 4. Sport Activity</summary>
public class SportActivity
{
    [Key] public int ActivityId { get; set; }
    public int CreatorId { get; set; }
    /// <summary>Set when a club representative organizes on behalf of a club.</summary>
    public int? ClubId { get; set; }
    public int SportTypeId { get; set; }
    /// <summary>Sport name typed by the student when the sport type is "Other" (e.g. "Frisbee"); null otherwise.</summary>
    [MaxLength(40)] public string? CustomSportName { get; set; }
    [MaxLength(80)] public string Title { get; set; } = "";
    [MaxLength(1000)] public string? Description { get; set; }
    public DateOnly ActivityDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    [MaxLength(160)] public string Location { get; set; } = "";
    /// <summary>Extra columns: coordinates of an off-campus place picked from the address suggestions (Photon / OpenStreetMap).
    /// Null when the student typed the address by hand or the activity is on campus.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    /// <summary>Extra column for the on/off campus filter.</summary>
    public bool IsOffCampus { get; set; }
    /// <summary>Extra column: campus facility used (when on campus).</summary>
    public int? FacilityId { get; set; }
    public int Capacity { get; set; }
    public SkillLevel SkillLevel { get; set; }
    public ActivityStatus Status { get; set; } = ActivityStatus.Open;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime StartsAt => ActivityDate.ToDateTime(StartTime);
    public DateTime EndsAt => ActivityDate.ToDateTime(EndTime);
}

/// <summary>SDD 3.4 – 5. Participation Request</summary>
public class ParticipationRequest
{
    [Key] public int RequestId { get; set; }
    public int ActivityId { get; set; }
    public int UserId { get; set; }
    public RequestStatus RequestStatus { get; set; } = RequestStatus.Pending;
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
    /// <summary>Extra column: attendance marked by the organizer after the activity (null = not marked).</summary>
    public bool? Attended { get; set; }
}

/// <summary>SDD 3.4 – 6. Waiting List</summary>
public class WaitingListEntry
{
    [Key] public int WaitingId { get; set; }
    public int ActivityId { get; set; }
    public int UserId { get; set; }
    public int Position { get; set; }
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    public WaitingStatus WaitingStatus { get; set; } = WaitingStatus.Waiting;
}

/// <summary>SDD 3.4 – 12. Rating</summary>
public class Rating
{
    [Key] public int RatingId { get; set; }
    public int ActivityId { get; set; }
    public int ReviewerId { get; set; }
    public int ReviewedUserId { get; set; }
    [Range(1, 5)] public int RatingScore { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>SDD 3.4 – 13. XP Record</summary>
public class XpRecord
{
    [Key] public int XpId { get; set; }
    public int UserId { get; set; }
    public int? ActivityId { get; set; }
    public int Points { get; set; }
    [MaxLength(60)] public string Reason { get; set; } = "";
    public DateTime EarnedAt { get; set; } = DateTime.UtcNow;
}
