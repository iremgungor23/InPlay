using InPlay.Helpers;
using InPlay.Services;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

public abstract class BaseController : Controller
{
    protected int CurrentUserId => User.GetUserId();

    /// <summary>Shows a success / error toast on the next page (Figma: Toast / Success, Toast / Error).</summary>
    protected void Toast(ServiceResult r, string? successTitle = null, string? errorTitle = null)
    {
        if (r.Succeeded) ToastOk(successTitle ?? r.Message, successTitle != null ? r.Message : null);
        else ToastError(errorTitle ?? r.Message, errorTitle != null ? r.Message : null);
    }

    protected void ToastOk(string title, string? body = null)
    {
        TempData["ToastType"] = "success"; TempData["ToastTitle"] = title; TempData["ToastBody"] = body;
    }

    protected void ToastError(string title, string? body = null)
    {
        TempData["ToastType"] = "error"; TempData["ToastTitle"] = title; TempData["ToastBody"] = body;
    }

    protected IActionResult BackTo(string? returnUrl, string fallbackAction, string fallbackController, object? routeValues = null) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(fallbackAction, fallbackController, routeValues);
}
