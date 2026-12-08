using Api.Data;
using Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Auth;

// Admins are chosen by the app owners and team through configuration (Admin:Emails), never through the app.
public class AdminRoster(IConfiguration config, AppDbContext db, ILogger<AdminRoster> logger)
{
    private HashSet<string> Emails { get; } =
        (config.GetSection("Admin:Emails").Get<string[]>() ?? [])
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e.Trim().ToUpperInvariant())
            .ToHashSet();

    // Startup: give Admin to verified users on the list and remove it from everyone else.
    public async Task SyncAsync()
    {
        var adminRoleId = await AdminRoleId();
        var current = await db.UserRoles
            .Where(ur => ur.RoleId == adminRoleId)
            .Select(ur => new { ur.UserId, ur.User.NormalizedEmail })
            .ToListAsync();

        var removed = current.Where(c => c.NormalizedEmail is null || !Emails.Contains(c.NormalizedEmail)).ToList();
        foreach (var r in removed)
            db.UserRoles.Remove(new UserRole { UserId = r.UserId, RoleId = adminRoleId });

        var currentIds = current.Select(c => c.UserId).ToHashSet();
        var added = await db.Users
            .Where(u => u.EmailConfirmed && u.NormalizedEmail != null && Emails.Contains(u.NormalizedEmail) && !currentIds.Contains(u.Id))
            .Select(u => u.Id)
            .ToListAsync();
        var now = DateTimeOffset.UtcNow;
        foreach (var id in added)
            db.UserRoles.Add(new UserRole { UserId = id, RoleId = adminRoleId, GrantedAt = now });

        await db.SaveChangesAsync();
        logger.LogInformation("Admin roster synced: {Configured} configured, {Added} added, {Removed} removed",
            Emails.Count, added.Count, removed.Count);
    }

    // Whether an email is on the Admin list. Such accounts must verify their email before getting Admin,
    // even when verification is otherwise switched off, so nobody can claim Admin by registering the address.
    public bool IsListed(string email) => Emails.Contains(email.Trim().ToUpperInvariant());

    // After email verification: a listed user becomes Admin without waiting for a restart.
    public async Task GrantIfListedAsync(User user)
    {
        if (user.NormalizedEmail is null || !Emails.Contains(user.NormalizedEmail)) return;
        var adminRoleId = await AdminRoleId();
        if (await db.UserRoles.AnyAsync(ur => ur.UserId == user.Id && ur.RoleId == adminRoleId)) return;
        db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = adminRoleId, GrantedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    private Task<Guid> AdminRoleId() =>
        db.Roles.Where(r => r.Name == Role.Admin).Select(r => r.Id).SingleAsync();
}
