using System.Security.Claims;
using Api.Audit;
using Api.Auth;
using Api.Data;
using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Endpoints;

public record UserSummary(
    Guid Id, string Email, string Status, bool EmailVerified,
    IReadOnlyList<string> Roles, string? DisplayName, DateTimeOffset CreatedAt);

public record UserPage(int Page, int PageSize, int Total, IReadOnlyList<UserSummary> Items);

public static class AdminUserEndpoints
{
    public static RouteGroupBuilder MapAdminUserEndpoints(this RouteGroupBuilder api)
    {
        var users = api.MapGroup("/users").WithTags("Admin").RequireAuthorization(Policies.AdminOnly);
        users.MapGet("", ListUsers);
        users.MapGet("/{id:guid}", GetUser);
        users.MapPut("/{id:guid}/roles", ReplaceRoles);
        users.MapPut("/{id:guid}/creator", SetCreator);
        return api;
    }

    public const int SearchMax = 200;

    // GET /users?page=1&pageSize=20&q=&status=: oldest first. q matches part of the email or the display
    // name, ignoring case; status is pending, active or suspended.
    private static async Task<IResult> ListUsers(AppDbContext db, int page = 1, int pageSize = 20, string? q = null, string? status = null)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Users.AsNoTracking();
        var search = q?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            if (search.Length > SearchMax)
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["q"] = [$"Search for at most {SearchMax} characters."] });
            var upper = search.ToUpperInvariant();
            var lower = search.ToLowerInvariant();
            query = query.Where(u => (u.NormalizedEmail != null && u.NormalizedEmail.Contains(upper))
                || (u.Profile != null && u.Profile.DisplayName != null && u.Profile.DisplayName.ToLower().Contains(lower)));
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<UserStatus>(status.Trim(), ignoreCase: true, out var wanted) || int.TryParse(status, out _))
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["Use pending, active or suspended."] });
            query = query.Where(u => u.Status == wanted);
        }

        var total = await query.CountAsync();
        var rows = await query
            .OrderBy(u => u.CreatedAt).ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(u => new
            {
                u.Id, u.Email, u.Status, u.EmailConfirmed, u.CreatedAt,
                DisplayName = u.Profile != null ? u.Profile.DisplayName : null,
                Roles = u.UserRoles.Select(ur => ur.Role.Name!).OrderBy(n => n).ToList(),
            })
            .ToListAsync();

        var items = rows.Select(r => new UserSummary(
            r.Id, r.Email!, r.Status.ToString().ToLowerInvariant(), r.EmailConfirmed,
            r.Roles, r.DisplayName, r.CreatedAt)).ToList();
        return TypedResults.Ok(new UserPage(page, pageSize, total, items));
    }

    // GET /users/{id}
    private static async Task<IResult> GetUser(Guid id, UserManager<User> users, AppDbContext db)
    {
        if (await users.FindByIdAsync(id.ToString()) is not { } user) return TypedResults.NotFound();
        return TypedResults.Ok(await UserEndpoints.BuildMe(user, users, db));
    }

    // PUT /users/{id}/roles  body: ["Parent","Specialist"]. Replaces every role except Admin, which is config-only.
    private static async Task<IResult> ReplaceRoles(
        Guid id, string[] roles, ClaimsPrincipal caller, UserManager<User> users, AppDbContext db, AuditLog audit)
    {
        var all = await db.Roles.ToDictionaryAsync(r => r.Name!, r => r.Id, StringComparer.OrdinalIgnoreCase);
        var unknown = roles.Where(r => !all.ContainsKey(r)).ToList();
        if (unknown.Count > 0)
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                { ["roles"] = [$"Unknown role(s): {string.Join(", ", unknown)}."] });
        if (roles.Any(r => string.Equals(r, Role.Admin, StringComparison.OrdinalIgnoreCase)))
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                { ["roles"] = ["Admin is managed by the app owners through configuration, not through the app."] });
        if (roles.Any(r => string.Equals(r, Role.Creator, StringComparison.OrdinalIgnoreCase)))
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                { ["roles"] = ["The Creator badge is granted and removed with PUT /users/{id}/creator, which needs a reason."] });

        if (await users.FindByIdAsync(id.ToString()) is not { } user) return TypedResults.NotFound();

        // Admin (config) and Creator (its own endpoint) are left as they are.
        var adminRoleId = all[Role.Admin];
        var creatorRoleId = all[Role.Creator];
        var wanted = roles.Select(r => all[r]).ToHashSet();
        var current = await db.UserRoles.Where(ur => ur.UserId == id && ur.RoleId != adminRoleId && ur.RoleId != creatorRoleId).ToListAsync();

        db.UserRoles.RemoveRange(current.Where(ur => !wanted.Contains(ur.RoleId)));

        var now = DateTimeOffset.UtcNow;
        var callerId = Guid.TryParse(users.GetUserId(caller), out var cid) ? cid : (Guid?)null;
        var newRoleIds = wanted.Except(current.Select(ur => ur.RoleId)).ToList();
        foreach (var roleId in newRoleIds)
            db.UserRoles.Add(new UserRole { UserId = id, RoleId = roleId, GrantedBy = callerId, GrantedAt = now });

        // Granting a role the user asked for at sign-up approves that request.
        var requests = await db.RoleRequests
            .Where(r => r.UserId == id && r.Status == RoleRequestStatus.Pending && wanted.Contains(r.RoleId))
            .ToListAsync();
        foreach (var r in requests)
        {
            r.Status = RoleRequestStatus.Approved;
            r.ReviewedBy = callerId;
            r.ReviewedAt = now;
        }

        // Audited only when something changed; saved with the change itself.
        var removedIds = current.Where(ur => !wanted.Contains(ur.RoleId)).Select(ur => ur.RoleId).ToList();
        if (newRoleIds.Count > 0 || removedIds.Count > 0)
        {
            var names = all.ToDictionary(kv => kv.Value, kv => kv.Key);
            audit.Record(callerId, AuditActions.UserRolesChanged, "user", id, new
            {
                added = newRoleIds.Select(r => names[r]).Order().ToArray(),
                removed = removedIds.Select(r => names[r]).Order().ToArray(),
                approvedRequests = requests.Count,
            });
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await UserEndpoints.BuildMe(user, users, db));
    }

    public record CreatorRequest(bool Granted, string? Reason);
    public const int MaxCreatorReasonLength = 500;

    // PUT /users/{id}/creator  body: { granted, reason }. Grants or removes the Creator badge, with a
    // required reason that goes into the audit entry (staff-written; never shown to the member). Setting
    // what's already there changes nothing and isn't audited.
    private static async Task<IResult> SetCreator(
        Guid id, CreatorRequest request, ClaimsPrincipal caller, UserManager<User> users, AppDbContext db, AuditLog audit)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxCreatorReasonLength)
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                { ["reason"] = [$"Give a reason of 1 to {MaxCreatorReasonLength} characters."] });
        if (await users.FindByIdAsync(id.ToString()) is not { } user) return TypedResults.NotFound();

        var roleId = await db.Roles.Where(r => r.Name == Role.Creator).Select(r => r.Id).SingleAsync();
        var has = await db.UserRoles.AnyAsync(ur => ur.UserId == id && ur.RoleId == roleId);
        if (has != request.Granted)
        {
            var callerId = Guid.TryParse(users.GetUserId(caller), out var cid) ? cid : (Guid?)null;
            if (request.Granted) db.UserRoles.Add(new UserRole { UserId = id, RoleId = roleId, GrantedBy = callerId, GrantedAt = DateTimeOffset.UtcNow });
            else db.UserRoles.RemoveRange(db.UserRoles.Where(ur => ur.UserId == id && ur.RoleId == roleId));
            audit.Record(callerId, request.Granted ? AuditActions.CreatorGranted : AuditActions.CreatorRemoved, "user", id, new { reason });
            await db.SaveChangesAsync();
        }
        return TypedResults.Ok(await UserEndpoints.BuildMe(user, users, db));
    }
}
