using System.Security.Claims;
using InPlay.Data;
using InPlay.Models.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace InPlay.Services;

/// <summary>Authentication & User Management Module (SDD 4.2)</summary>
public class AuthService
{
    public const string PurposeVerifyEmail = "verify-email";
    public const string PurposeResetPassword = "reset-password";

    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _hasher;
    private readonly ITimeLimitedDataProtector _protector;
    private readonly InPlayOptions _opt;
    private readonly ActivityLogService _log;

    public AuthService(AppDbContext db, IPasswordHasher<User> hasher, IDataProtectionProvider dp,
        IOptions<InPlayOptions> opt, ActivityLogService log)
    {
        _db = db; _hasher = hasher; _opt = opt.Value; _log = log;
        _protector = dp.CreateProtector("InPlay.AccountTokens").ToTimeLimitedDataProtector();
    }

    public string Domain => _opt.UniversityEmailDomain;

    public static string NormalizeEmail(string email) => (email ?? "").Trim().ToLowerInvariant();

    public bool ValidateUniversityEmailDomain(string email) =>
        NormalizeEmail(email).EndsWith("@" + Domain) && NormalizeEmail(email).Length > Domain.Length + 1;

    public static bool IsStrongPassword(string? p) => p != null && p.Length >= 8 && p.Any(char.IsDigit);

    public User? FindByEmail(string email) => _db.Users.FirstOrDefault(u => u.Email == NormalizeEmail(email));

    public (ServiceResult result, User? user) RegisterUser(string firstName, string lastName, string email, string password, IEnumerable<int> sportTypeIds)
    {
        email = NormalizeEmail(email);
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
            return (ServiceResult.Fail("Please enter your first and last name."), null);
        if (!ValidateUniversityEmailDomain(email))
            return (ServiceResult.Fail($"Only @{Domain} addresses can register."), null);
        if (!IsStrongPassword(password))
            return (ServiceResult.Fail("Password must be at least 8 characters and contain a number."), null);

        lock (_db.Sync)
        {
            // one registration per address, also when the 6-digit code was never entered
            // (that student logs in to get a new code, or uses "Forgot password?")
            var existing = _db.Users.FirstOrDefault(u => u.Email == email);
            if (existing != null)
                return (ServiceResult.Fail(existing.EmailVerified
                    ? "An account with this email already exists."
                    : "This email is already registered but not verified yet. Log in to enter your code or get a new one."), null);

            var user = new User { Email = email, Role = Roles.Student, EmailVerified = false };
            user.FullName = $"{firstName.Trim()} {lastName.Trim()}";
            user.PasswordHash = _hasher.HashPassword(user, password);
            _db.Users.Add(user);
            _db.SaveChanges();
            foreach (var id in sportTypeIds.Distinct().Where(id => _db.SportTypes.Any(s => s.SportTypeId == id)))
                _db.SportPreferences.Add(new SportPreference { UserId = user.UserId, SportTypeId = id });
            _db.SaveChanges();
            _log.Log(user.UserId, "UserRegistered", user.UserId);
            return (ServiceResult.Ok(), user);
        }
    }

    public (ServiceResult result, User? user) LoginUser(string email, string password)
    {
        var user = FindByEmail(email);
        if (user == null || _hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? "") == PasswordVerificationResult.Failed)
            return (ServiceResult.Fail("Incorrect email or password. Please try again."), null);
        if (!user.EmailVerified)
            return (ServiceResult.Fail("Please verify your email address first. Enter the 6-digit code we sent you."), user);
        return (ServiceResult.Ok(), user);
    }

    public async Task SignInAsync(HttpContext http, User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role),
            new(PasswordStampClaim, PasswordStamp(user.PasswordHash))   // checked on every request (Program.cs)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        _log.Log(user.UserId, "Login");
    }

    public async Task LogoutUserAsync(HttpContext http) =>
        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

    // ---------- tokens (stateless, signed & time limited)
    public string CreateToken(int userId, string purpose, TimeSpan lifetime) =>
        _protector.Protect($"{purpose}|{userId}", lifetime);

    public int? ReadToken(string? token, string purpose)
    {
        if (string.IsNullOrEmpty(token)) return null;
        try
        {
            var parts = _protector.Unprotect(token).Split('|');
            return parts.Length == 2 && parts[0] == purpose && int.TryParse(parts[1], out var id) ? id : null;
        }
        catch { return null; }
    }

    // ---------- password reset link (single use)
    // The link carries a short fingerprint of the current password hash. As soon as the password changes,
    // the fingerprint no longer matches → the same link can't be used a second time.
    // The login cookie carries it too: after a password change the sessions on other devices end.
    public const string PasswordStampClaim = "InPlay.PasswordStamp";
    public static string PasswordStamp(string passwordHash) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(passwordHash)))[..16];

    public string CreateResetToken(User user, TimeSpan lifetime) =>
        _protector.Protect($"{PurposeResetPassword}|{user.UserId}|{PasswordStamp(user.PasswordHash)}", lifetime);

    public User? ReadResetToken(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        try
        {
            var parts = _protector.Unprotect(token).Split('|');
            if (parts.Length != 3 || parts[0] != PurposeResetPassword || !int.TryParse(parts[1], out var id)) return null;
            var user = _db.Users.FirstOrDefault(u => u.UserId == id);
            return user != null && PasswordStamp(user.PasswordHash) == parts[2] ? user : null;
        }
        catch { return null; }
    }

    // ---------- e-mail verification with a 6-digit code
    public const int CodeMinutes = 15;          // a code is valid for 15 minutes
    public const int CodeMaxAttempts = 5;       // after 5 wrong tries a new code is needed
    public const int ResendWaitSeconds = 60;    // at most one new code per minute

    /// <summary>Creates a new random code for the user, stores only its hash and returns the code (to be e-mailed).</summary>
    public (ServiceResult result, string? code) CreateVerificationCode(User user)
    {
        lock (_db.Sync)
        {
            var u = _db.Users.First(x => x.UserId == user.UserId);
            if (u.EmailVerified) return (ServiceResult.Fail("This account is already verified. You can log in."), null);
            if (u.VerificationCodeSentAt != null && (DateTime.UtcNow - u.VerificationCodeSentAt.Value).TotalSeconds < ResendWaitSeconds)
                return (ServiceResult.Fail($"Please wait a minute before asking for a new code."), null);

            var code = System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6"); // 000000–999999
            u.VerificationCodeHash = _hasher.HashPassword(u, code);   // stored like a password: hashed, never in plain text
            u.VerificationCodeExpiresAt = DateTime.UtcNow.AddMinutes(CodeMinutes);
            u.VerificationCodeSentAt = DateTime.UtcNow;
            u.VerificationAttempts = 0;
            _db.SaveChanges();
            return (ServiceResult.Ok(), code);
        }
    }

    /// <summary>If the e-mail couldn't be sent, let the student ask for a new code right away.</summary>
    public void ForgetCodeSentTime(int userId)
    {
        lock (_db.Sync)
        {
            var u = _db.Users.FirstOrDefault(x => x.UserId == userId);
            if (u == null) return;
            u.VerificationCodeSentAt = null;
            _db.SaveChanges();
        }
    }

    /// <summary>Checks the code the student typed. On success the account becomes verified.</summary>
    public (ServiceResult result, User? user) VerifyEmailCode(string? email, string? code)
    {
        code = new string((code ?? "").Where(char.IsDigit).ToArray());
        lock (_db.Sync)
        {
            var u = FindByEmail(email ?? "");
            if (u == null) return (ServiceResult.Fail("Account not found. Please register first."), null);
            if (u.EmailVerified) return (ServiceResult.Fail("This email is already verified. Please log in."), null);
            if (u.VerificationCodeHash == null || u.VerificationCodeExpiresAt == null || u.VerificationCodeExpiresAt < DateTime.UtcNow)
                return (ServiceResult.Fail("This code has expired. Send a new code."), null);
            if (u.VerificationAttempts >= CodeMaxAttempts)
                return (ServiceResult.Fail("Too many wrong attempts. Send a new code."), null);
            if (code.Length != 6 || _hasher.VerifyHashedPassword(u, u.VerificationCodeHash, code) == PasswordVerificationResult.Failed)
            {
                u.VerificationAttempts++;
                _db.SaveChanges();
                int left = CodeMaxAttempts - u.VerificationAttempts;
                return (ServiceResult.Fail(left > 0 ? $"Wrong code. {left} attempt(s) left." : "Too many wrong attempts. Send a new code."), null);
            }
            u.EmailVerified = true;
            u.VerificationCodeHash = null; u.VerificationCodeExpiresAt = null; u.VerificationAttempts = 0;
            _db.SaveChanges();
            _log.Log(u.UserId, "EmailVerified", u.UserId);
            return (ServiceResult.Ok("Your email is verified. Welcome to InPlay!"), u);
        }
    }

    public ServiceResult ResetPassword(string? token, string newPassword, string confirm)
    {
        if (ReadResetToken(token) == null) return ServiceResult.Fail("This reset link is invalid, expired or has already been used.");
        if (!IsStrongPassword(newPassword)) return ServiceResult.Fail("Password must be at least 8 characters and contain a number.");
        if (newPassword != confirm) return ServiceResult.Fail("Passwords don't match.");
        lock (_db.Sync)
        {
            var user = ReadResetToken(token);   // read again inside the lock (two tabs can't both use the link)
            if (user == null) return ServiceResult.Fail("This reset link is invalid, expired or has already been used.");
            user.PasswordHash = _hasher.HashPassword(user, newPassword);   // → the link stops working
            // the link was opened from the university inbox, so the address is proven as well
            if (!user.EmailVerified)
            {
                user.EmailVerified = true;
                user.VerificationCodeHash = null; user.VerificationCodeExpiresAt = null; user.VerificationAttempts = 0;
            }
            _db.SaveChanges();
            _log.Log(user.UserId, "PasswordReset", user.UserId);
        }
        return ServiceResult.Ok("Your password has been reset. You can log in now.");
    }

    public ServiceResult ChangePassword(int userId, string current, string newPassword, string confirm)
    {
        lock (_db.Sync)
        {
            var user = _db.Users.First(u => u.UserId == userId);
            if (_hasher.VerifyHashedPassword(user, user.PasswordHash, current ?? "") == PasswordVerificationResult.Failed)
                return ServiceResult.Fail("Current password is incorrect.");
            if (!IsStrongPassword(newPassword)) return ServiceResult.Fail("New password must be at least 8 characters and contain a number.");
            if (newPassword != confirm) return ServiceResult.Fail("New passwords don't match.");
            user.PasswordHash = _hasher.HashPassword(user, newPassword);
            _db.SaveChanges();
            _log.Log(userId, "PasswordChanged", userId);
        }
        return ServiceResult.Ok("Password updated.");
    }
}
