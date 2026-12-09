using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Profiles;

// What other people may see about a user: the display name they chose, and nothing else. Never the
// email, first or last name, date of birth, phone, user id or anything about their children.
public record PublicProfile(string DisplayName)
{
    // Shown for someone who hasn't set a display name yet.
    public const string DefaultDisplayName = "Village member";

    public static async Task<Dictionary<Guid, PublicProfile>> ForUsersAsync(AppDbContext db, IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        var names = await db.Profiles.AsNoTracking().Where(p => ids.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.DisplayName, ct);
        return ids.ToDictionary(id => id, id =>
            names.GetValueOrDefault(id) is { } name && !string.IsNullOrWhiteSpace(name)
                ? new PublicProfile(name.Trim())
                : new PublicProfile(DefaultDisplayName));
    }
}
