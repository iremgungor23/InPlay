using InPlay.Data;
using InPlay.Models.Entities;

namespace InPlay.Services;

/// <summary>Notification Management Module (SDD 4.2)</summary>
public class NotificationService
{
    private readonly AppDbContext _db;
    public NotificationService(AppDbContext db) => _db = db;

    public void CreateNotification(int userId, NotificationType type, string message, string? link = null)
    {
        lock (_db.Sync)
        {
            _db.Notifications.Add(new Notification { UserId = userId, NotificationType = type, Message = message, Link = link });
            _db.SaveChanges();
        }
    }

    public List<Notification> GetUserNotifications(int userId, int take = 20) =>
        _db.Notifications.Where(n => n.UserId == userId).OrderByDescending(n => n.CreatedAt).Take(take).ToList();

    public int UnreadCount(int userId) => _db.Notifications.Count(n => n.UserId == userId && !n.IsRead);

    public void MarkNotificationAsRead(int userId, int notificationId)
    {
        lock (_db.Sync)
        {
            var n = _db.Notifications.FirstOrDefault(x => x.NotificationId == notificationId && x.UserId == userId);
            if (n != null) { n.IsRead = true; _db.SaveChanges(); }
        }
    }

    public void MarkAllAsRead(int userId)
    {
        lock (_db.Sync)
        {
            foreach (var n in _db.Notifications.Where(x => x.UserId == userId && !x.IsRead).ToList()) n.IsRead = true;
            _db.SaveChanges();
        }
    }
}

/// <summary>Records critical operations for traceability (SDD 3.5).</summary>
public class ActivityLogService
{
    private readonly AppDbContext _db;
    public ActivityLogService(AppDbContext db) => _db = db;

    public void Log(int? userId, string actionType, int? relatedRecordId = null)
    {
        lock (_db.Sync)
        {
            _db.ActivityLogs.Add(new ActivityLog { UserId = userId, ActionType = actionType, RelatedRecordId = relatedRecordId });
            _db.SaveChanges();
        }
    }
}
