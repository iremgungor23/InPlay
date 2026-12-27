using InPlay.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

/// <summary>Bell icon dropdown (03c · Notifications panel).</summary>
[Authorize]
public class NotificationsController : BaseController
{
    private readonly NotificationService _notify;
    public NotificationsController(NotificationService notify) => _notify = notify;

    [HttpPost]
    public IActionResult MarkAllRead(string? returnUrl)
    {
        _notify.MarkAllAsRead(CurrentUserId);
        return BackTo(returnUrl, "Index", "Home");
    }

    /// <summary>Marks one notification as read and follows its link.</summary>
    [HttpGet]
    public IActionResult Open(int id)
    {
        var n = _notify.GetUserNotifications(CurrentUserId, 100).FirstOrDefault(x => x.NotificationId == id);
        _notify.MarkNotificationAsRead(CurrentUserId, id);
        return n?.Link != null && Url.IsLocalUrl(n.Link) ? LocalRedirect(n.Link) : RedirectToAction("Index", "Home");
    }
}
