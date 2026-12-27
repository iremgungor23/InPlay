using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace InPlay.Services;

public interface IEmailSender
{
    /// <param name="devPreview">Short text (code or link) shown on the page in Development when no real e-mail is sent.</param>
    Task SendAsync(string to, string subject, string htmlBody, string? devPreview = null);
}

/// <summary>SMTP settings – appsettings.json → "Smtp" (the password belongs in user-secrets, not in the file).</summary>
public class SmtpOptions
{
    public string? Host { get; set; }          // e.g. smtp.gmail.com
    public int Port { get; set; } = 587;
    public string? User { get; set; }          // the sending account
    public string? Password { get; set; }      // Gmail: a 16-character App Password
    public string FromName { get; set; } = "InPlay";
    public string? FromAddress { get; set; }   // defaults to User
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(User) && !string.IsNullOrWhiteSpace(Password);
}

/// <summary>Sends real e-mails over SMTP (STARTTLS) with MailKit.</summary>
public class SmtpEmailSender : IEmailSender
{
    private readonly SmtpOptions _o;
    private readonly ILogger<SmtpEmailSender> _log;
    public SmtpEmailSender(Microsoft.Extensions.Options.IOptions<SmtpOptions> o, ILogger<SmtpEmailSender> log) { _o = o.Value; _log = log; }

    public async Task SendAsync(string to, string subject, string htmlBody, string? devPreview = null)
    {
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(_o.FromName, _o.FromAddress ?? _o.User!)); // only used when IsConfigured
        msg.To.Add(MailboxAddress.Parse(to));
        msg.Subject = subject;
        msg.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        using var smtp = new SmtpClient();
        // The certificate is still fully validated (trusted, not expired, right host name). Only the online
        // revocation-list lookup is skipped: on macOS it often can't complete and then the whole connection fails
        // ("An incomplete certificate revocation check occurred").
        smtp.CheckCertificateRevocation = false;
        await smtp.ConnectAsync(_o.Host!, _o.Port, SecureSocketOptions.StartTls);
        await smtp.AuthenticateAsync(_o.User!, _o.Password!);
        await smtp.SendAsync(msg);
        await smtp.DisconnectAsync(true);
        _log.LogInformation("E-mail sent to {To} | {Subject}", to, subject);
    }
}

/// <summary>
/// Development e-mail sender (used when "Smtp" is not configured): writes the mail to the log and keeps
/// the last code / link per address so the "Check your inbox" pages can show it.
/// </summary>
public class DevEmailSender : IEmailSender
{
    private readonly ILogger<DevEmailSender> _log;
    private static readonly Dictionary<string, string> LastPreview = new(StringComparer.OrdinalIgnoreCase);

    public DevEmailSender(ILogger<DevEmailSender> log) => _log = log;

    public Task SendAsync(string to, string subject, string htmlBody, string? devPreview = null)
    {
        _log.LogInformation("DEV E-MAIL to {To} | {Subject} | {Preview}", to, subject, devPreview);
        if (devPreview != null) lock (LastPreview) LastPreview[to] = devPreview;
        return Task.CompletedTask;
    }

    public static string? GetLastPreview(string email)
    {
        lock (LastPreview) return LastPreview.TryGetValue(email, out var l) ? l : null;
    }
}
