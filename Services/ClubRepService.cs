using InPlay.Data;
using InPlay.Models.Entities;

namespace InPlay.Services;

/// <summary>Club Representative Authorization Module (SDD 4.2)</summary>
public class ClubRepService
{
    public static readonly string[] AllowedRoles = { "President", "Vice President", "Team Captain" };

    private readonly AppDbContext _db;
    private readonly NotificationService _notify;
    private readonly ActivityLogService _log;

    public ClubRepService(AppDbContext db, NotificationService notify, ActivityLogService log)
    { _db = db; _notify = notify; _log = log; }

    public string ClubName(int clubId) => _db.Clubs.FirstOrDefault(c => c.ClubId == clubId)?.DisplayName ?? "Club";

    public List<Club> GetAuthorizedClubs(int userId)
    {
        var ids = _db.ClubRepresentativeAuthorizations
            .Where(a => a.UserId == userId && a.AuthorizationStatus == AuthorizationStatus.Approved)
            .Select(a => a.ClubId).ToHashSet();
        // deactivated clubs can't organize new activities
        return _db.Clubs.Where(c => ids.Contains(c.ClubId) && c.IsActive).OrderBy(c => c.ClubName).ToList();
    }

    public bool CheckClubRepresentativePermission(int userId, int clubId) =>
        _db.ClubRepresentativeAuthorizations.Any(a => a.UserId == userId && a.ClubId == clubId && a.AuthorizationStatus == AuthorizationStatus.Approved);

    public List<ClubRepresentativeAuthorization> GetUserApplications(int userId) =>
        _db.ClubRepresentativeAuthorizations.Where(a => a.UserId == userId).OrderByDescending(a => a.RequestedAt).ToList();

    public ServiceResult Apply(int userId, int clubId, string role, string? note, bool confirmed)
    {
        if (!_db.Clubs.Any(c => c.ClubId == clubId && c.IsActive)) return ServiceResult.Fail("Please choose a club / team.");
        if (!AllowedRoles.Contains(role)) return ServiceResult.Fail("Please choose your role.");
        if (note != null && note.Length > 300) return ServiceResult.Fail("The note can be at most 300 characters.");
        if (!confirmed) return ServiceResult.Fail("Please confirm that you currently hold this role.");
        lock (_db.Sync)
        {
            if (_db.ClubRepresentativeAuthorizations.Any(a => a.UserId == userId && a.ClubId == clubId &&
                (a.AuthorizationStatus == AuthorizationStatus.Pending || a.AuthorizationStatus == AuthorizationStatus.Approved)))
                return ServiceResult.Fail($"You already have an active application or permission for {ClubName(clubId)}.");
            var app = new ClubRepresentativeAuthorization { UserId = userId, ClubId = clubId, ClubRole = role, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim() };
            _db.ClubRepresentativeAuthorizations.Add(app);
            _db.SaveChanges();
            _log.Log(userId, "ClubRepApplied", app.AuthorizationId);
        }
        return ServiceResult.Ok("Application submitted. The Sports Office will review it.");
    }

    // ---------------- admin
    public List<ClubRepresentativeAuthorization> GetRequests(AuthorizationStatus? status) =>
        _db.ClubRepresentativeAuthorizations.Where(a => status == null || a.AuthorizationStatus == status)
            .OrderBy(a => a.AuthorizationStatus).ThenByDescending(a => a.RequestedAt).ToList();

    public int PendingCount() => _db.ClubRepresentativeAuthorizations.Count(a => a.AuthorizationStatus == AuthorizationStatus.Pending);

    public ServiceResult Review(int adminId, int authorizationId, bool approve)
    {
        lock (_db.Sync)
        {
            var a = _db.ClubRepresentativeAuthorizations.FirstOrDefault(x => x.AuthorizationId == authorizationId);
            if (a == null) return ServiceResult.Fail("Application not found.");
            if (a.AuthorizationStatus != AuthorizationStatus.Pending) return ServiceResult.Fail("This application has already been reviewed.");
            a.AuthorizationStatus = approve ? AuthorizationStatus.Approved : AuthorizationStatus.Rejected;
            a.ReviewedBy = adminId;
            a.ReviewedAt = DateTime.UtcNow;
            _db.SaveChanges();
            _notify.CreateNotification(a.UserId, NotificationType.ClubRepDecision,
                $"Your club representative application for {ClubName(a.ClubId)} was {(approve ? "approved" : "rejected")}", "/Profile");
            _log.Log(adminId, approve ? "ClubRepApproved" : "ClubRepRejected", a.AuthorizationId);
            var name = _db.Users.FirstOrDefault(u => u.UserId == a.UserId)?.FullName;
            return ServiceResult.Ok($"{name} – {ClubName(a.ClubId)}: {(approve ? "approved" : "rejected")}.");
        }
    }

    public ServiceResult RevokeClubRepresentativePermission(int adminId, int authorizationId)
    {
        lock (_db.Sync)
        {
            var a = _db.ClubRepresentativeAuthorizations.FirstOrDefault(x => x.AuthorizationId == authorizationId);
            if (a == null || a.AuthorizationStatus != AuthorizationStatus.Approved) return ServiceResult.Fail("Permission not found.");
            a.AuthorizationStatus = AuthorizationStatus.Revoked;
            a.ReviewedBy = adminId; a.ReviewedAt = DateTime.UtcNow;
            _db.SaveChanges();
            _notify.CreateNotification(a.UserId, NotificationType.ClubRepDecision, $"Your representative permission for {ClubName(a.ClubId)} was revoked", "/Profile");
            _log.Log(adminId, "ClubRepRevoked", a.AuthorizationId);
        }
        return ServiceResult.Ok("Permission revoked.");
    }
}
