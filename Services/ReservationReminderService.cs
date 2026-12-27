using InPlay.Data;
using InPlay.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace InPlay.Services;

/// <summary>
/// Reservation reminder (Notification Management Module, SDD 4.2).
/// Runs in the background while the web app is running: every 5 minutes it looks for confirmed bookings
/// that start within the next 24 hours and sends the student one "your booking is coming up" notification.
/// </summary>
public class ReservationReminderService : BackgroundService
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RemindBefore = TimeSpan.FromHours(24);
    /// <summary>Bookings made shortly before they start get no reminder (the student just booked it).</summary>
    public static readonly TimeSpan MinLeadTime = TimeSpan.FromHours(3);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ReservationReminderService> _logger;

    public ReservationReminderService(IServiceScopeFactory scopes, ILogger<ReservationReminderService> logger)
    {
        _scopes = scopes; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);   // let the app finish starting
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                int sent = SendDueReminders(scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                    scope.ServiceProvider.GetRequiredService<PolicyService>(), DateTime.Now);
                if (sent > 0) _logger.LogInformation("Sent {Count} reservation reminder(s)", sent);
            }
            catch (Exception ex) { _logger.LogError(ex, "Reservation reminder check failed"); }
            await Task.Delay(CheckEvery, stoppingToken);
        }
    }

    /// <summary>Sends the reminders that are due at <paramref name="now"/> (local time). Returns how many were sent.</summary>
    public static int SendDueReminders(AppDbContext db, PolicyService policy, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var lastDay = DateOnly.FromDateTime(now + RemindBefore);
        lock (db.Sync)
        {
            var due = db.FacilityReservations
                .Where(r => r.ReservationStatus == ReservationStatus.Confirmed && r.ReminderSentAt == null &&
                            r.ReservationDate >= today && r.ReservationDate <= lastDay)
                .ToList()
                .Where(r => r.StartsAt > now && r.StartsAt <= now + RemindBefore &&
                            r.StartsAt - r.CreatedAt.ToLocalTime() >= MinLeadTime)
                .ToList();
            foreach (var r in due)
            {
                var facility = db.SportsFacilities.AsNoTracking().FirstOrDefault(f => f.FacilityId == r.FacilityId)?.FacilityName ?? "your facility";
                string when = (r.ReservationDate == today ? "today" : "tomorrow") + $" at {r.StartTime:HH\\:mm}";
                string message;
                string link;
                if (r.ActivityId != null)
                {
                    var title = db.SportActivities.AsNoTracking().FirstOrDefault(a => a.ActivityId == r.ActivityId)?.Title ?? "your activity";
                    message = $"Reminder: “{title}” at {facility} {when}. Don’t forget your teammates are counting on you.";
                    link = $"/Activities/Details/{r.ActivityId}";
                }
                else
                {
                    message = $"Reminder: {facility} {when}. Can’t make it? Cancel it on the Facilities page — no-shows are restricted for {policy.RestrictionDays} days.";
                    link = "/Facilities";
                }
                db.Notifications.Add(new Notification { UserId = r.UserId, NotificationType = NotificationType.ReservationReminder, Message = message, Link = link });
                r.ReminderSentAt = DateTime.UtcNow;
            }
            if (due.Count > 0) db.SaveChanges();
            return due.Count;
        }
    }
}
