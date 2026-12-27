using InPlay.Models.Entities;
using InPlay.Services;
using InPlay.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

[AllowAnonymous]
public class AccountController : BaseController
{
    private readonly AuthService _auth;
    private readonly UserService _users;
    private readonly IEmailSender _email;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<AccountController> _logger;

    public AccountController(AuthService auth, UserService users, IEmailSender email, IWebHostEnvironment env, ILogger<AccountController> logger)
    { _auth = auth; _users = users; _email = email; _env = env; _logger = logger; }

    // ---------------- 01 · Login / 01b · Login – Error
    [HttpGet]
    public IActionResult Login(string? returnUrl)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        return View(new LoginVm { ReturnUrl = returnUrl });
    }

    [HttpPost]
    public async Task<IActionResult> Login(LoginVm vm)
    {
        var local = (vm.Email ?? "").Trim();
        vm.Email = local.Contains('@') ? local : $"{local}@{_auth.Domain}";
        var (result, user) = _auth.LoginUser(vm.Email, vm.Password);
        if (!result.Succeeded)
        {
            vm.Error = result.Message;
            vm.ShowResendVerification = user != null && !user.EmailVerified;
            vm.Password = "";
            return View(vm);
        }
        await _auth.SignInAsync(HttpContext, user!);
        if (user!.Role == Roles.Admin) return RedirectToAction("Facilities", "Admin");
        return BackTo(vm.ReturnUrl, "Index", "Home");
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await _auth.LogoutUserAsync(HttpContext);
        return RedirectToAction(nameof(Login));
    }

    // ---------------- 02 · Register
    [HttpGet]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Home");
        return View(new RegisterVm { Sports = _users.GetSportTypes() });
    }

    [HttpPost]
    public async Task<IActionResult> Register(RegisterVm vm)
    {
        var local = (vm.EmailLocal ?? "").Trim();
        var email = local.Contains('@') ? local : $"{local}@{_auth.Domain}";
        if (vm.Password != vm.ConfirmPassword)
        {
            vm.Error = "Passwords don't match.";
            vm.Password = vm.ConfirmPassword = "";
            vm.Sports = _users.GetSportTypes();
            return View(vm);
        }
        var (result, user) = _auth.RegisterUser(vm.FirstName, vm.LastName, email, vm.Password, vm.SportTypeIds);
        if (!result.Succeeded)
        {
            vm.Error = result.Message;
            vm.Password = "";
            vm.Sports = _users.GetSportTypes();
            return View(vm);
        }
        var sent = await SendVerificationAsync(user!);
        if (!sent.Succeeded) ToastError(sent.Message);
        return RedirectToAction(nameof(VerifyEmailSent), new { email = user!.Email });
    }

    // ---------------- 02b · Email Verification (6-digit code sent to the university address)
    [HttpGet]
    public IActionResult VerifyEmailSent(string? email) => View(VerifyVm(email ?? ""));

    /// <summary>Page model incl. the countdowns (how long the code is still valid, when a new one can be sent).</summary>
    private EmailSentVm VerifyVm(string email, string? error = null)
    {
        var u = _auth.FindByEmail(email);
        var now = DateTime.UtcNow;
        int Secs(DateTime? t) => t == null ? 0 : Math.Max(0, (int)Math.Ceiling((t.Value - now).TotalSeconds));
        return new EmailSentVm
        {
            Email = email, Error = error, DevLink = DevPreview(email),
            CodeSecondsLeft = u == null || u.EmailVerified ? 0 : Secs(u.VerificationCodeExpiresAt),
            ResendSecondsLeft = u?.VerificationCodeSentAt == null ? 0 : Secs(u.VerificationCodeSentAt.Value.AddSeconds(AuthService.ResendWaitSeconds))
        };
    }

    [HttpPost]
    public async Task<IActionResult> VerifyCode(string? email, string? code)
    {
        var (result, user) = _auth.VerifyEmailCode(email, code);
        if (!result.Succeeded)
            return View("VerifyEmailSent", VerifyVm(email ?? "", result.Message));
        await _auth.SignInAsync(HttpContext, user!);          // verified → logged in straight away
        ToastOk("Email verified", result.Message);
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    public async Task<IActionResult> ResendVerification(string? email)
    {
        var user = _auth.FindByEmail(email ?? "");
        if (user != null && !user.EmailVerified)
        {
            var result = await SendVerificationAsync(user);
            if (!result.Succeeded) ToastError(result.Message);
            else ToastOk("New code sent", $"Check {user.Email}");
        }
        return RedirectToAction(nameof(VerifyEmailSent), new { email });
    }

    private async Task<ServiceResult> SendVerificationAsync(User user)
    {
        var (result, code) = _auth.CreateVerificationCode(user);
        if (!result.Succeeded) return result;
        try
        {
            await _email.SendAsync(user.Email, $"{code} is your InPlay verification code",
                $"<p>Hi {System.Net.WebUtility.HtmlEncode(user.FullName)},</p>" +
                $"<p>Your InPlay verification code is:</p><p style=\"font-size:28px;font-weight:700;letter-spacing:6px\">{code}</p>" +
                $"<p>It is valid for {AuthService.CodeMinutes} minutes. If you didn't create an InPlay account, you can ignore this e-mail.</p>",
                code);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Verification e-mail to {Email} failed", user.Email);
            _auth.ForgetCodeSentTime(user.UserId);
            return ServiceResult.Fail("We couldn't send the e-mail right now. Please try again in a minute.");
        }
    }

    /// <summary>Development only (no SMTP): the last code / link "sent" to this address.</summary>
    private string? DevPreview(string email) => _email is DevEmailSender && _env.IsDevelopment() ? DevEmailSender.GetLastPreview(email) : null;

    // ---------------- 01c · Forgot Password / 01d · Link Sent / 01e · Set New Password
    [HttpGet]
    public IActionResult ForgotPassword() => View();

    [HttpPost]
    public async Task<IActionResult> ForgotPassword(string? email)
    {
        var local = (email ?? "").Trim();
        email = AuthService.NormalizeEmail(local.Contains('@') ? local : $"{local}@{_auth.Domain}");
        if (!_auth.ValidateUniversityEmailDomain(email))
        {
            ViewBag.Error = $"Enter your @{_auth.Domain} email address.";
            ViewBag.Email = email;
            return View();
        }
        // also for accounts whose 6-digit code was never entered: opening the link proves the address (AuthService.ResetPassword)
        if (_auth.FindByEmail(email) == null)
        {
            ViewBag.Error = "No account is registered with this email address.";
            ViewBag.Email = email;
            return View();
        }
        await SendResetAsync(email);
        return RedirectToAction(nameof(ForgotPasswordSent), new { email });
    }

    [HttpGet]
    public IActionResult ForgotPasswordSent(string? email)
    {
        email ??= "";
        return View(new EmailSentVm { Email = email, DevLink = DevPreview(email) });
    }

    [HttpPost]
    public async Task<IActionResult> ResendReset(string? email)
    {
        email = AuthService.NormalizeEmail(email ?? "");
        if (_auth.FindByEmail(email) == null)
        {
            ToastError("No account is registered with this email address.");
            return RedirectToAction(nameof(ForgotPassword));
        }
        await SendResetAsync(email);
        ToastOk("Reset link sent again", $"Check {email}");
        return RedirectToAction(nameof(ForgotPasswordSent), new { email });
    }

    private async Task SendResetAsync(string email)
    {
        var user = _auth.FindByEmail(email);
        if (user == null) return;
        var token = _auth.CreateResetToken(user, TimeSpan.FromMinutes(30));
        var link = Url.Action(nameof(ResetPassword), "Account", new { token }, Request.Scheme)!;
        try
        {
            await _email.SendAsync(user.Email, "Reset your InPlay password",
                $"<p>Click the link to choose a new password (valid for 30 minutes, works once): <a href=\"{link}\">Reset password</a></p>", link);
        }
        catch (Exception ex) { _logger.LogError(ex, "Password reset e-mail to {Email} failed", user.Email); }
    }

    [HttpGet]
    public IActionResult ResetPassword(string token)
    {
        var user = _auth.ReadResetToken(token);
        if (user == null)
        {
            ToastError("This reset link is invalid, expired or has already been used.");
            return RedirectToAction(nameof(ForgotPassword));
        }
        return View(new ResetPasswordVm { Token = token, Email = user.Email });
    }

    [HttpPost]
    public IActionResult ResetPassword(ResetPasswordVm vm)
    {
        var result = _auth.ResetPassword(vm.Token, vm.NewPassword, vm.ConfirmPassword);
        if (!result.Succeeded)
        {
            vm.Error = result.Message;
            vm.NewPassword = vm.ConfirmPassword = "";
            return View(vm);
        }
        ToastOk("Password reset", result.Message);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult AccessDenied() => View();

    // Privacy notice (personal data, KVKK No. 6698) – open to everyone, linked from Register, Login and Edit Profile
    [HttpGet]
    public IActionResult Privacy() => View();
}
