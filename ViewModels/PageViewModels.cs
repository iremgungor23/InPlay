using InPlay.Models.Entities;
using InPlay.Services;

namespace InPlay.ViewModels;

// ---------------- Account
public class LoginVm
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
    public string? Error { get; set; }
    public bool ShowResendVerification { get; set; }
}

public class RegisterVm
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    /// <summary>Part before @isik.edu.tr (a full address is accepted too).</summary>
    public string EmailLocal { get; set; } = "";
    public string Password { get; set; } = "";
    public string ConfirmPassword { get; set; } = "";
    public List<int> SportTypeIds { get; set; } = new();
    public List<SportType> Sports { get; set; } = new();
    public string? Error { get; set; }
}

public class EmailSentVm
{
    public string Email { get; set; } = "";
    public string? DevLink { get; set; }   // Development only: the code / link that would be e-mailed
    public string? Error { get; set; }
    /// <summary>Seconds until the current verification code expires (0 = expired / no code). Drives the countdown.</summary>
    public int CodeSecondsLeft { get; set; }
    /// <summary>Seconds until "Send a new code" may be used again.</summary>
    public int ResendSecondsLeft { get; set; }
}

public class ResetPasswordVm
{
    public string Token { get; set; } = "";
    public string Email { get; set; } = "";
    public string NewPassword { get; set; } = "";
    public string ConfirmPassword { get; set; } = "";
    public string? Error { get; set; }
}

// ---------------- My Activities
public class RequestRowVm
{
    public ParticipationRequest Request { get; set; } = null!;
    public string Name { get; set; } = "";
    public string Sports { get; set; } = "";
    public double? Rating { get; set; }
    public int Played { get; set; }
}

public class CompletedRowVm
{
    public ActivityCardVm Card { get; set; } = null!;
    public int XpEarned { get; set; }
    public List<XpLine> XpLines { get; set; } = new();
    public int RatedCount { get; set; }
    public int TeammateCount { get; set; }
    public bool CanTakeAttendance { get; set; }
    public int AbsentCount { get; set; }
    public bool AttendanceTaken { get; set; }
}

public class ActivityAttendancePage
{
    public SportActivity Activity { get; set; } = null!;
    public string SportName { get; set; } = "";
    public List<(ParticipationRequest req, string name)> Participants { get; set; } = new();
    public int RestrictionDays { get; set; }
    public bool CanEdit { get; set; }
}

public class MyActivitiesPage
{
    public string Tab { get; set; } = "organizing";
    public int OrganizingCount { get; set; }
    public int JoinedCount { get; set; }
    public int WaitingCount { get; set; }
    public List<ActivityCardVm> Organizing { get; set; } = new();
    public ActivityCardVm? Selected { get; set; }
    public Dictionary<int, int> PendingCounts { get; set; } = new();
    public List<RequestRowVm> Requests { get; set; } = new();
    public List<PersonVm> Participants { get; set; } = new();
    public List<ActivityCardVm> Joined { get; set; } = new();
    public List<ActivityCardVm> Waiting { get; set; } = new();
    public List<CompletedRowVm> Completed { get; set; } = new();
    public RatePanelVm? Rate { get; set; }
    public List<(FacilityReservation r, string facility)> Reservations { get; set; } = new();
}

public class RatePanelVm
{
    public SportActivity Activity { get; set; } = null!;
    public string SportName { get; set; } = "";
    public List<PersonVm> Teammates { get; set; } = new();
    public Dictionary<int, int> Existing { get; set; } = new();
    public string ReturnUrl { get; set; } = "/MyActivities?tab=completed";
}

// ---------------- Facilities
public class FacilitiesPage
{
    public List<SportsFacility> Facilities { get; set; } = new();
    public WeekGrid Grid { get; set; } = null!;
    public SlotCell? Selected { get; set; }
    public List<(FacilityReservation r, string facility)> Upcoming { get; set; } = new();
    public int MyUpcomingCount { get; set; }
    public int? SelectedBookedCount { get; set; }
}

public class MyReservationsPage
{
    public List<(FacilityReservation r, string facility)> Upcoming { get; set; } = new();
    public List<(FacilityReservation r, string facility)> Past { get; set; } = new();
}

public class TrainingItemVm
{
    public ClubTrainingSchedule Training { get; set; } = null!;
    public string Club { get; set; } = "";
    public string Facility { get; set; } = "";
}

// ---------------- Leaderboard
public class LeaderboardPage
{
    public LeaderboardPeriod Period { get; set; }
    public List<(LeaderboardRow row, string name)> Rows { get; set; } = new();
    public (LeaderboardRow row, string name)? Me { get; set; }
    public int? BehindXp { get; set; }
}

// ---------------- Profile
public class HistoryRowVm
{
    public SportActivity Activity { get; set; } = null!;
    public string Sport { get; set; } = "";
    public int Xp { get; set; }
    public bool CanRate { get; set; }
    public bool Rated { get; set; }
}

public class ProfilePage
{
    public User User { get; set; } = null!;
    public double? Rating { get; set; }
    public int RatingCount { get; set; }
    public int Xp { get; set; }
    public int Played { get; set; }
    public List<string> Sports { get; set; } = new();
    public List<(ClubRepresentativeAuthorization auth, string club)> Clubs { get; set; } = new();
    public List<HistoryRowVm> History { get; set; } = new();
}

public class EditProfileVm
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Email { get; set; } = "";
    public List<int> SportTypeIds { get; set; } = new();
    public List<SportType> Sports { get; set; } = new();
    public string? ProfileError { get; set; }
    public string? PasswordError { get; set; }
}

public class ChangePasswordVm
{
    public string CurrentPassword { get; set; } = "";
    public string NewPassword { get; set; } = "";
    public string ConfirmPassword { get; set; } = "";
}

public class ClubRepApplyVm
{
    public int ClubId { get; set; }
    public string ClubRole { get; set; } = "Team Captain";
    public string? Note { get; set; }
    public bool Confirm { get; set; }
    public List<Club> Clubs { get; set; } = new();
    public List<(ClubRepresentativeAuthorization auth, string club)> Applications { get; set; } = new();
    public string? Error { get; set; }
}

// ---------------- Admin
public class FacilityEditVm
{
    public int FacilityId { get; set; }
    public string FacilityName { get; set; } = "";
    public int? SportTypeId { get; set; }
    public TimeOnly OpenTime { get; set; } = new(9, 0);
    public TimeOnly CloseTime { get; set; } = new(19, 0);
    public List<DayOfWeek> OpenDays { get; set; } = new();   // empty when no box is ticked → validation error
    public int SlotMinutes { get; set; } = 60;
    public bool IsShared { get; set; }
    public int Capacity { get; set; } = 20;
    public FacilityStatus AvailabilityStatus { get; set; }
    public string? Description { get; set; }
}

public class AdminFacilitiesPage
{
    public int FacilityCount { get; set; }
    public int ReservationsThisWeek { get; set; }
    public int WeeklyTrainings { get; set; }
    public int PendingRequests { get; set; }
    public List<SportsFacility> Facilities { get; set; } = new();
    public List<SportType> Sports { get; set; } = new();
    public SportsFacility? DeleteCandidate { get; set; }
}

public class FacilityFormPage
{
    public FacilityEditVm Form { get; set; } = new();
    public bool IsEdit => Form.FacilityId > 0;
    public List<SportType> Sports { get; set; } = new();
    public string? Error { get; set; }
}

// ---------------- Admin → Clubs
public class ClubEditVm
{
    public int ClubId { get; set; }
    public string ClubName { get; set; } = "";
    public ClubCategory Category { get; set; } = ClubCategory.Mixed;
    public int? SportTypeId { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ClubFormPage
{
    public ClubEditVm Form { get; set; } = new();
    public bool IsEdit => Form.ClubId > 0;
    public List<SportType> Sports { get; set; } = new();
    public string? Error { get; set; }
}

public class ClubRowVm
{
    public Club Club { get; set; } = new();
    public string Sport { get; set; } = "—";
    public int Trainings { get; set; }
    public int Representatives { get; set; }
    public int Activities { get; set; }
    public bool HasRecords { get; set; }   // also past records → can't be deleted, only deactivated
}

public class AdminClubsPage
{
    public List<ClubRowVm> Rows { get; set; } = new();
    public string Filter { get; set; } = "all";   // all | men | women | mixed | inactive
    public int ActiveCount { get; set; }
    public int WomenCount { get; set; }
    public int MenCount { get; set; }
    public int InactiveCount { get; set; }
    public ClubRowVm? DeleteCandidate { get; set; }
}

public class TrainingFormVm
{
    public int TrainingId { get; set; }
    public int ClubId { get; set; }
    public int FacilityId { get; set; }
    public List<DayOfWeek> Days { get; set; } = new();
    public TimeOnly Start { get; set; } = new(16, 0);
    public TimeOnly End { get; set; } = new(18, 0);
    public bool Weekly { get; set; } = true;
    public DateOnly? ValidUntil { get; set; }
}

public class AdminTrainingPage
{
    public int? FacilityId { get; set; }
    public List<SportsFacility> Facilities { get; set; } = new();
    public List<Club> Clubs { get; set; } = new();
    public Dictionary<DayOfWeek, List<TrainingItemVm>> ByDay { get; set; } = new();
}

public class TrainingFormPage
{
    public TrainingFormVm Form { get; set; } = new();
    public bool IsEdit => Form.TrainingId > 0;
    /// <summary>Facility filter of the list page, so "Cancel"/"Save" return to the same view.</summary>
    public int? FilterFacilityId { get; set; }
    public List<SportsFacility> Facilities { get; set; } = new();
    public List<Club> Clubs { get; set; } = new();
    public string? Error { get; set; }
}

public class AdminReservationsPage
{
    public List<SportsFacility> Facilities { get; set; } = new();
    public WeekGrid Grid { get; set; } = null!;
    /// <summary>Non-cancelled bookings of the week, per slot cell.</summary>
    public Dictionary<(DateOnly, TimeOnly), int> Counts { get; set; } = new();
    public int WeekTotal { get; set; }
    public DateOnly? SelDate { get; set; }
    public TimeOnly? SelTime { get; set; }
    public List<AdminBooking> Selected { get; set; } = new();
}

public class AdminAttendancePage
{
    public string Tab { get; set; } = "review";
    public int RestrictionDays { get; set; }
    public List<AttendanceRow> ToReview { get; set; } = new();
    public List<AttendanceRow> Attended { get; set; } = new();
    public List<AttendanceRow> NoShows { get; set; } = new();
    public List<RestrictedStudent> Restricted { get; set; } = new();
}

public class RepRequestRowVm
{
    public ClubRepresentativeAuthorization Auth { get; set; } = null!;
    public User User { get; set; } = null!;
    public string Club { get; set; } = "";
}

public class AdminRepRequestsPage
{
    public string Tab { get; set; } = "pending";
    public int PendingCount { get; set; }
    public List<RepRequestRowVm> Rows { get; set; } = new();
}
