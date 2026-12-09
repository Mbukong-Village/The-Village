using Api.Communities;
using Api.Data;
using Api.Data.Entities;
using Api.Journey;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Api.Cohorts;

public record ReconcileResult(int Changes, int Events)
{
    public static readonly ReconcileResult None = new(0, 0);
}

// Brings a family's Monthly community memberships in line with the children's ages.
// Idempotent: a second run with nothing changed does nothing. Safe when two copies of the app
// run it at once: the unique index on (user, community) rejects the slower copy's inserts, and the
// row version (xmin) rejects its updates to rows the other copy changed. The slower copy rolls back
// everything, move events included, reloads and plans again, which then finds nothing left to do.
public class CohortService(
    AppDbContext db, AgeCalculationEngine engine, IOptions<CohortSettings> settings, TimeProvider time,
    ILogger<CohortService> log)
{
    public async Task<ReconcileResult> ReconcileAsync(Guid familyId, CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await ReconcileOnceAsync(familyId, ct); }
            catch (DbUpdateException e) when (attempt < 3 && (e is DbUpdateConcurrencyException ||
                e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }))
            {
                log.LogInformation("Reconcile for family {FamilyId} lost a race (attempt {Attempt}); retrying", familyId, attempt);
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<ReconcileResult> ReconcileOnceAsync(Guid familyId, CancellationToken ct)
    {
        var ownerId = await db.Families.Where(f => f.Id == familyId).Select(f => (Guid?)f.OwnerUserId).SingleOrDefaultAsync(ct);
        if (ownerId is not { } userId) return ReconcileResult.None;

        var children = await db.Children.Where(c => c.FamilyId == familyId)
            .Select(c => new PlannerChild(c.BirthYear, c.BirthMonth)).ToListAsync(ct);
        var communities = await db.Communities.AsNoTracking().Where(c => c.Kind == CommunityKind.Monthly)
            .Select(c => new PlannerCommunity(c.Id, c.Key!, c.SortOrder, c.IsActive && c.ArchivedAt == null))
            .ToListAsync(ct);
        var rows = await db.CommunityMemberships
            .Where(m => m.UserId == userId && m.Community.Kind == CommunityKind.Monthly)
            .ToListAsync(ct);

        var plan = new CohortPlanner(engine, settings.Value.HighestMonth).Plan(
            children, communities, rows.Select(r => new PlannerMembership(r.CommunityId, r.LeftAt is null, r.OptedOut)).ToList());
        if (plan.IsEmpty) return ReconcileResult.None;

        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var byCommunity = rows.ToDictionary(r => r.CommunityId);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var id in plan.Add)
            db.CommunityMemberships.Add(new CommunityMembership
            {
                Id = Guid.NewGuid(), UserId = userId, CommunityId = id, JoinedAt = now, Source = MembershipSource.Auto,
            });
        foreach (var id in plan.Reopen)
        {
            var row = byCommunity[id];
            row.LeftAt = null;
            row.JoinedAt = now;
            row.Source = MembershipSource.Auto;
        }
        foreach (var id in plan.End) byCommunity[id].LeftAt = now;
        db.CommunityMembershipEvents.AddRange(
            plan.Add.Concat(plan.Reopen).Select(id => MembershipEvents.New(userId, id, MembershipEventType.Joined, MembershipEventCause.Automatic, now))
                .Concat(plan.End.Select(id => MembershipEvents.New(userId, id, MembershipEventType.Left, MembershipEventCause.Automatic, now))));
        db.CohortMoveEvents.AddRange(plan.Moves.Select(m => new CohortMoveEvent
        {
            Id = Guid.NewGuid(), UserId = userId, FromCommunityId = m.From, ToCommunityId = m.To, MovedOn = today, CreatedAt = now,
        }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new ReconcileResult(plan.Add.Count + plan.Reopen.Count + plan.End.Count, plan.Moves.Count);
    }
}
