using Api.Cohorts;
using Api.Data;
using Api.Data.Entities;
using Api.Endpoints;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Journey;

// The family's journey: the family record, and the dashboard built from each child's age.
// Stage text, limits and milestones are read from the database, so the content team can edit them.
public class FamilyJourneyService(AppDbContext db, AgeCalculationEngine engine, CohortService cohorts, TimeProvider time)
{
    public const int MilestonesPerChild = 3;

    // Returns the parent's family, creating it the first time. If two first calls race,
    // the unique index on owner_user_id rejects the second insert and it reads the winner's row.
    public async Task<Family> GetOrCreateFamilyAsync(Guid userId, CancellationToken ct = default)
    {
        if (await db.Families.SingleOrDefaultAsync(f => f.OwnerUserId == userId, ct) is { } existing)
            return existing;

        var family = new Family { Id = Guid.NewGuid(), OwnerUserId = userId, CreatedAt = time.GetUtcNow() };
        db.Families.Add(family);
        try
        {
            await db.SaveChangesAsync(ct);
            return family;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(family).State = EntityState.Detached;
            return await db.Families.SingleAsync(f => f.OwnerUserId == userId, ct);
        }
    }

    public async Task<DashboardResponse> GetDashboardAsync(Guid userId, CancellationToken ct = default)
    {
        var family = await GetOrCreateFamilyAsync(userId, ct);
        await cohorts.ReconcileAsync(family.Id, ct);

        var names = await db.Profiles.AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => new { p.DisplayName, p.FirstName })
            .SingleOrDefaultAsync(ct);

        // Oldest first; expected babies (future due months) sort last.
        var children = await db.Children.AsNoTracking()
            .Where(c => c.FamilyId == family.Id)
            .OrderBy(c => c.BirthYear).ThenBy(c => c.BirthMonth).ThenBy(c => c.CreatedAt)
            .ToListAsync(ct);

        var stages = await db.JourneyStages.AsNoTracking()
            .Select(s => new
            {
                s.MinAgeMonths,
                s.MaxAgeMonths,
                Stage = new DashboardStage(s.Name, s.Summary, s.Milestones
                    .OrderBy(m => m.Id).Take(MilestonesPerChild)
                    .Select(m => new DashboardMilestone(m.Title, m.Description)).ToList()),
            })
            .ToListAsync(ct);

        var cards = children.Select(c =>
        {
            AgeResult age;
            try { age = engine.Calculate(c.BirthYear, c.BirthMonth); }
            catch (ArgumentOutOfRangeException)
            {
                // Turned 18 since being added: still shown, but outside every range and stage.
                return new DashboardChild(c.Id, c.Nickname, "18+", null, null);
            }

            var stage = age.AgeInMonths is not { } m
                ? stages.FirstOrDefault(s => s.MinAgeMonths is null)
                : stages.FirstOrDefault(s => s.MinAgeMonths <= m && m <= s.MaxAgeMonths);
            return new DashboardChild(c.Id, c.Nickname, age.Label, age.AgeRange, stage?.Stage);
        }).ToList();

        return new DashboardResponse(names?.DisplayName ?? names?.FirstName, cards);
    }
}
