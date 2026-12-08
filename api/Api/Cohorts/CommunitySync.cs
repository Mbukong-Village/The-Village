using Api.Data;
using Api.Data.Entities;
using Api.Journey;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Api.Cohorts;

// Keeps the Monthly communities in line with Cohorts:HighestMonth: "Expecting", "Month 0" … "Month N",
// then one community per age range that extends past month N. Missing ones are created, unused ones
// are marked inactive (never deleted, so history stays). Runs at startup; safe to run more than once
// and from two copies of the app at the same time.
public class CommunitySync(AppDbContext db, IOptions<CohortSettings> settings, TimeProvider time)
{
    public const int MaxHighestMonth = 215;

    public record Desired(string Key, string Name, int? MonthNumber, int SortOrder);

    public static IReadOnlyList<Desired> DesiredMonthly(int highestMonth)
    {
        if (highestMonth is < 0 or > MaxHighestMonth)
            throw new InvalidOperationException($"Cohorts:HighestMonth must be between 0 and {MaxHighestMonth}.");

        var list = new List<Desired> { new("expecting", "Expecting", null, 0) };
        for (var m = 0; m <= highestMonth; m++)
            list.Add(new($"month-{m}", $"Month {m}", m, m + 1));
        foreach (var r in AgeCalculationEngine.AgeRanges.Where(r => r.MaxMonths > highestMonth))
            list.Add(new(RangeKey(r.Key), r.Label, r.MinMonths, 1000 + r.MinMonths!.Value));
        return list;
    }

    public static string RangeKey(string ageRangeKey) => $"range-{ageRangeKey}";

    public async Task SyncAsync(CancellationToken ct = default)
    {
        var desired = DesiredMonthly(settings.Value.HighestMonth);
        var byKey = desired.ToDictionary(d => d.Key);
        var existing = await db.Communities.Where(c => c.Kind == CommunityKind.Monthly).ToListAsync(ct);

        foreach (var c in existing)
        {
            var wanted = byKey.TryGetValue(c.Key!, out var d);
            c.IsActive = wanted;
            if (wanted) { c.Name = d!.Name; c.MonthNumber = d.MonthNumber; c.SortOrder = d.SortOrder; }
        }

        var now = time.GetUtcNow();
        var have = existing.Select(c => c.Key).ToHashSet();
        db.Communities.AddRange(desired.Where(d => !have.Contains(d.Key)).Select(d => new Community
        {
            Id = Guid.NewGuid(), Key = d.Key, Name = d.Name, Kind = CommunityKind.Monthly,
            MonthNumber = d.MonthNumber, SortOrder = d.SortOrder, IsActive = true, CreatedAt = now,
        }));

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another copy created them first; its result is the same.
            db.ChangeTracker.Clear();
        }
    }
}
