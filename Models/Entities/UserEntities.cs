using System.ComponentModel.DataAnnotations;

namespace InPlay.Models.Entities;

/// <summary>SDD 3.4 – 1. User</summary>
public class User
{
    [Key] public int UserId { get; set; }
    [MaxLength(120)] public string FullName { get; set; } = "";
    [MaxLength(160)] public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    [MaxLength(20)] public string Role { get; set; } = Roles.Student;
    public bool EmailVerified { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // ---- e-mail verification code (6 digits, sent to the university address)
    /// <summary>Hash of the last code sent (the code itself is never stored).</summary>
    [MaxLength(200)] public string? VerificationCodeHash { get; set; }
    public DateTime? VerificationCodeExpiresAt { get; set; }   // UTC
    public DateTime? VerificationCodeSentAt { get; set; }      // UTC, for the "resend" wait time
    public int VerificationAttempts { get; set; }              // wrong guesses for the current code
}

/// <summary>SDD 3.4 – 3. Sport Type</summary>
public class SportType
{
    [Key] public int SportTypeId { get; set; }
    [MaxLength(60)] public string SportName { get; set; } = "";
}

/// <summary>SDD 3.4 – 2. Sport Preference</summary>
public class SportPreference
{
    [Key] public int PreferenceId { get; set; }
    public int UserId { get; set; }
    public int SportTypeId { get; set; }
}

/// <summary>SDD 3.4 – 14. Notification</summary>
public class Notification
{
    [Key] public int NotificationId { get; set; }
    public int UserId { get; set; }
    public NotificationType NotificationType { get; set; }
    [MaxLength(400)] public string Message { get; set; } = "";
    /// <summary>Optional in-app link (extra column, not in SDD list).</summary>
    [MaxLength(200)] public string? Link { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>SDD 3.4 – 15. Activity Log (traceability of critical operations)</summary>
public class ActivityLog
{
    [Key] public int LogId { get; set; }
    public int? UserId { get; set; }
    [MaxLength(80)] public string ActionType { get; set; } = "";
    public int? RelatedRecordId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
