using InPlay.Data;
using InPlay.Models.Entities;

namespace InPlay.Services;

/// <summary>User profile & preference operations (part of Authentication & User Management Module).</summary>
public class UserService
{
    private readonly AppDbContext _db;
    private readonly ActivityLogService _log;
    public UserService(AppDbContext db, ActivityLogService log) { _db = db; _log = log; }

    public User? GetUserById(int id) => _db.Users.FirstOrDefault(u => u.UserId == id);

    public Dictionary<int, User> GetUsers(IEnumerable<int> ids)
    {
        var set = ids.ToHashSet();
        return _db.Users.Where(u => set.Contains(u.UserId)).ToDictionary(u => u.UserId);
    }

    public string GetName(int id) => GetUserById(id)?.FullName ?? "Unknown";

    public List<SportType> GetSportTypes() => _db.SportTypes.OrderBy(s => s.SportTypeId).ToList();

    public SportType? GetSportType(int id) => _db.SportTypes.FirstOrDefault(s => s.SportTypeId == id);

    public List<int> GetUserPreferences(int userId) =>
        _db.SportPreferences.Where(p => p.UserId == userId).Select(p => p.SportTypeId).ToList();

    public ServiceResult UpdateUserProfile(int userId, string firstName, string lastName, IEnumerable<int> sportTypeIds)
    {
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
            return ServiceResult.Fail("Please enter your first and last name.");
        lock (_db.Sync)
        {
            var user = _db.Users.First(u => u.UserId == userId);
            user.FullName = $"{firstName.Trim()} {lastName.Trim()}";
            foreach (var p in _db.SportPreferences.Where(p => p.UserId == userId).ToList()) _db.SportPreferences.Remove(p);
            foreach (var id in sportTypeIds.Distinct().Where(id => _db.SportTypes.Any(s => s.SportTypeId == id)))
                _db.SportPreferences.Add(new SportPreference { UserId = userId, SportTypeId = id });
            _db.SaveChanges();
            _log.Log(userId, "ProfileUpdated", userId);
        }
        return ServiceResult.Ok("Profile updated.");
    }

    public static (string first, string last) SplitName(string fullName)
    {
        var parts = (fullName ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1) return (fullName ?? "", "");
        return (string.Join(' ', parts[..^1]), parts[^1]);
    }
}
