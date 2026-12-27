using InPlay.Models.Entities;
using InPlay.Services;

namespace InPlay.ViewModels;

public class ActivityForm
{
    public int ActivityId { get; set; }
    /// <summary>0 = myself, otherwise ClubId (club representatives only).</summary>
    public int OrganizeAs { get; set; }
    public int SportTypeId { get; set; } = 1;
    /// <summary>Required when SportTypeId is the "Other" sport type.</summary>
    public string? CustomSportName { get; set; }
    public string Title { get; set; } = "";
    public DateOnly? Date { get; set; }
    public TimeOnly? StartTime { get; set; }
    public int DurationMinutes { get; set; } = 90;
    public bool IsOffCampus { get; set; }
    /// <summary>True when opened from the Facilities calendar (campus facility + slot are fixed).</summary>
    public bool FromCalendar { get; set; }
    public int? FacilityId { get; set; }
    public string? OffCampusLocation { get; set; }
    /// <summary>Filled by the address suggestions (hidden inputs); empty when the address was typed by hand.
    /// Kept as text with a dot ("41.1745") so a Turkish computer (decimal comma) can't misread it.</summary>
    public string? Latitude { get; set; }
    public string? Longitude { get; set; }
    public int Capacity { get; set; } = 6;
    public SkillLevel SkillLevel { get; set; } = SkillLevel.Intermediate;
    public string? Description { get; set; }
}

public class ActivityFormPage
{
    public ActivityForm Form { get; set; } = new();
    public bool IsEdit => Form.ActivityId > 0;
    public List<SportType> Sports { get; set; } = new();
    public List<SportsFacility> Facilities { get; set; } = new();
    public List<Club> Clubs { get; set; } = new();
    public Dictionary<string, string> Errors { get; set; } = new();
    public int CurrentParticipants { get; set; }
    public string? ClubName { get; set; }
    public string? FacilityCheck { get; set; }
    public bool FacilityCheckOk { get; set; }
}

public class ActivityFilter
{
    public string? Q { get; set; }
    public List<int> Sports { get; set; } = new();
    /// <summary>all | on | off</summary>
    public string Campus { get; set; } = "all";
    /// <summary>any | today | tomorrow | week | weekend</summary>
    public string Date { get; set; } = "any";
    /// <summary>any | morning | afternoon | evening</summary>
    public string Time { get; set; } = "any";
    public int? FacilityId { get; set; }
    public SkillLevel? Skill { get; set; }
}

/// <summary>Everything an activity card needs (Home, Explore).</summary>
public class ActivityCardVm
{
    public SportActivity Activity { get; set; } = null!;
    public string SportName { get; set; } = "";
    public string HostName { get; set; } = "";
    public int HostUserId { get; set; }
    public bool HostIsClub { get; set; }
    public int Accepted { get; set; }
    public int Waiting { get; set; }
    public UserActivityState State { get; set; }
    public int? WaitingPosition { get; set; }
    public string? Reason { get; set; }
    public bool IsFull => Accepted >= Activity.Capacity;
    public int SpotsLeft => Math.Max(0, Activity.Capacity - Accepted);
}

public class ExplorePage
{
    public ActivityFilter Filter { get; set; } = new();
    public List<ActivityCardVm> Cards { get; set; } = new();
    public List<SportType> Sports { get; set; } = new();
    public List<SportsFacility> Facilities { get; set; } = new();
    public int TotalOpen { get; set; }
}

public class PersonVm
{
    public int UserId { get; set; }
    public string Name { get; set; } = "";
    public double? Rating { get; set; }
    public string? Extra { get; set; }
}

public class ActivityDetailPage
{
    public ActivityCardVm Card { get; set; } = null!;
    public PersonVm Organizer { get; set; } = null!;
    public int OrganizerActivities { get; set; }
    public List<PersonVm> Participants { get; set; } = new();
    public List<PersonVm> WaitingList { get; set; } = new();
    public string? FacilityName { get; set; }
    public bool CanRate { get; set; }
}

public class HomePage
{
    public string FirstName { get; set; } = "";
    public int ActivitiesThisWeek { get; set; }
    public int PendingRequests { get; set; }
    public List<ActivityCardVm> Recommended { get; set; } = new();
    public List<UpcomingItem> Upcoming { get; set; } = new();
    public SportActivity? ToRate { get; set; }
    public int ToRateCount { get; set; }
}

public record UpcomingItem(DateTime When, string Title, string Sub, string Tag, string TagCss, string Link);
