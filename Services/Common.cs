namespace InPlay.Services;

public record ServiceResult(bool Succeeded, string Message, int? Id = null)
{
    public static ServiceResult Ok(string message = "", int? id = null) => new(true, message, id);
    public static ServiceResult Fail(string message) => new(false, message);
}

public class InPlayOptions
{
    public string UniversityEmailDomain { get; set; } = "isik.edu.tr";
    public int NoShowRestrictionDays { get; set; } = 14;
}

public static class ParticipationRules
{
    /// <summary>Organizers can remove accepted participants only until this many hours before the start.</summary>
    public const int RemoveLockHours = 2;

    public static bool CanRemoveParticipants(DateTime startsAt) => DateTime.Now < startsAt.AddHours(-RemoveLockHours);
}

public static class XpRules
{
    public const int CompleteActivity = 20;
    public const int OrganizeActivity = 30;
    public const int RateTeammates = 10;
    public const int FiveStarRating = 5;
    public const int FirstActivityOfWeek = 15;
}
