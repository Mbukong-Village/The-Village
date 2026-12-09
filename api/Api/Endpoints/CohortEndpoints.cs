using Api.Audit;
using Api.Auth;
using Api.Cohorts;
using Api.Data;
using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Endpoints;

// The parent's own groups only: never other members, never child details.
public record GroupSummary(Guid Id, string Name, string Kind, DateTimeOffset JoinedAt);
public record GroupMove(string? From, string? To, DateOnly MovedOn);
public record FamilyGroupsResponse(IReadOnlyList<GroupSummary> Groups, IReadOnlyList<GroupMove> RecentMoves);

public static class CohortEndpoints
{
    public const int RecentMoveDays = 30;

    public static RouteGroupBuilder MapCohortEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/admin/cohorts/reconcile", RunReconcile).WithTags("Admin").RequireAuthorization(Policies.AdminOnly);
        api.MapGet("/family/groups", GetGroups).WithTags("Family").RequireAuthorization(Policies.ParentOnly);
        return api;
    }

    // POST /admin/cohorts/reconcile: runs the daily job now. Returns counts only, and audits who ran it.
    private static async Task<IResult> RunReconcile(
        ICohortReconcileJob job, HttpContext ctx, UserManager<User> users, AppDbContext db, AuditLog audit, CancellationToken ct)
    {
        var result = await job.RunAsync(ct);
        var actorId = Guid.TryParse(users.GetUserId(ctx.User), out var id) ? id : (Guid?)null;
        audit.Record(actorId, AuditActions.CohortsReconcileRun, details: new { result.Families, result.Moves, result.Failed });
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(result);
    }

    // GET /family/groups: current groups, and moves in the last 30 days.
    private static async Task<IResult> GetGroups(
        HttpContext ctx, UserManager<User> users, AppDbContext db, CohortService cohorts, TimeProvider time,
        CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();

        // Bring groups up to date first (a parent may look before tonight's run).
        var familyId = await db.Families.Where(f => f.OwnerUserId == userId).Select(f => (Guid?)f.Id).SingleOrDefaultAsync(ct);
        if (familyId is { } id) await cohorts.ReconcileAsync(id, ct);

        var groups = await db.CommunityMemberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.LeftAt == null && m.Community.ArchivedAt == null)
            .OrderBy(m => m.Community.Kind).ThenBy(m => m.Community.SortOrder).ThenBy(m => m.Community.Name)
            .Select(m => new { m.Community.Id, m.Community.Name, m.Community.Kind, m.JoinedAt })
            .ToListAsync(ct);

        var since = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(-RecentMoveDays);
        var moves = await db.CohortMoveEvents.AsNoTracking()
            .Where(e => e.UserId == userId && e.MovedOn >= since)
            .OrderByDescending(e => e.MovedOn).ThenByDescending(e => e.CreatedAt)
            .Select(e => new GroupMove(e.From != null ? e.From.Name : null, e.To != null ? e.To.Name : null, e.MovedOn))
            .ToListAsync(ct);

        return TypedResults.Ok(new FamilyGroupsResponse(
            groups.Select(g => new GroupSummary(g.Id, g.Name, g.Kind.ToString().ToLowerInvariant(), g.JoinedAt)).ToList(),
            moves));
    }
}
