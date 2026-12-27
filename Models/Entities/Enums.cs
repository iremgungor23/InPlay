namespace InPlay.Models.Entities;

public static class Roles
{
    public const string Student = "Student";
    public const string Admin = "Admin";
}

public enum SkillLevel { AllLevels = 0, Beginner = 1, Intermediate = 2, Advanced = 3 }

/// <summary>Stored status. "Full" is derived from accepted participant count vs capacity.</summary>
public enum ActivityStatus { Open = 0, Completed = 1, Cancelled = 2 }

/// <summary>Participation Request: Pending → Accepted / Rejected; Accepted → Left / Removed; Pending → Cancelled.</summary>
public enum RequestStatus { Pending = 0, Accepted = 1, Rejected = 2, Cancelled = 3, Left = 4, Removed = 5 }

/// <summary>Waiting List: Waiting → Confirmed / Left.</summary>
public enum WaitingStatus { Waiting = 0, Confirmed = 1, Left = 2 }

public enum FacilityStatus { Active = 0, Maintenance = 1 }

/// <summary>Which students the club / team is for. Mixed clubs show only their name.</summary>
public enum ClubCategory { Mixed = 0, Men = 1, Women = 2 }

/// <summary>Facility Reservation: Confirmed → Cancelled / Attended / NoShow.</summary>
public enum ReservationStatus { Confirmed = 0, Cancelled = 1, Attended = 2, NoShow = 3 }

/// <summary>Club Representative Application: Pending → Approved / Rejected; Approved → Revoked.</summary>
public enum AuthorizationStatus { Pending = 0, Approved = 1, Rejected = 2, Revoked = 3 }

public enum NotificationType
{
    JoinRequest, RequestAccepted, RequestRejected, WaitingListPromoted, ParticipantLeft,
    ActivityUpdated, ActivityCancelled, ReservationReminder, RateReminder, ClubRepDecision, General
}
