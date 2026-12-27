using System.Globalization;
using System.Security.Claims;
using InPlay.Models.Entities;

namespace InPlay.Helpers;

public static class UserExtensions
{
    public static int GetUserId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    public static bool IsAdmin(this ClaimsPrincipal user) => user.IsInRole(Roles.Admin);
}

public static class Ui
{
    public static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>CSS modifier used for sport chips, progress bars and icons (see site.css).</summary>
    public static string SportKey(string sport) => sport switch
    {
        "Basketball" => "basketball",
        "Football" or "American Football" or "Flag Football" => "football",
        "Tennis" or "Padel" or "Badminton" => "tennis",
        "Volleyball" or "Beach Volleyball" => "volleyball",
        "Running" or "Cycling" or "Hiking" => "running",
        "Table Tennis" => "tabletennis",
        "Fitness" or "Yoga" or "Swimming" => "fitness",
        _ => "other"
    };

    public static string Initials(string name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        var first = parts[0][..1];
        var last = parts.Length > 1 ? parts[^1][..1] : "";
        return (first + last).ToUpper(new CultureInfo("tr-TR"));
    }

    private static readonly string[] AvatarColors = { "av-orange", "av-blue", "av-purple", "av-green", "av-teal", "av-red", "av-navy", "av-amber" };
    public static string AvatarClass(int userId) => AvatarColors[Math.Abs(userId) % AvatarColors.Length];

    public static string Skill(SkillLevel s) => s switch
    {
        SkillLevel.AllLevels => "All levels",
        _ => s.ToString()
    };

    public static string Date(DateOnly d) => d.ToString("ddd, d MMM", En);
    public static string LongDate(DateOnly d) => d.ToString("dddd, d MMMM", En);
    public static string Time(TimeOnly t) => t.ToString("HH:mm", En);
    public static string When(DateOnly d, TimeOnly t) => $"{Date(d)} · {Time(t)}";

    public static string Ago(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
        if (span.TotalDays < 2) return "Yesterday";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays} days ago";
        return utc.ToLocalTime().ToString("d MMM", En);
    }

    public static string Greeting()
    {
        var h = DateTime.Now.Hour;
        return h < 12 ? "Good morning" : h < 18 ? "Good afternoon" : "Good evening";
    }

    public static string Xp(int xp) => xp.ToString("N0", En);

    /// <summary>Renders an &lt;option&gt; (avoids tag-helper processing so "selected" works reliably).</summary>
    public static Microsoft.AspNetCore.Html.IHtmlContent Opt(object? value, string text, bool selected)
    {
        var enc = System.Text.Encodings.Web.HtmlEncoder.Default;
        return new Microsoft.AspNetCore.Html.HtmlString(
            $"<option value=\"{enc.Encode(value?.ToString() ?? "")}\"{(selected ? " selected" : "")}>{enc.Encode(text)}</option>");
    }
}
