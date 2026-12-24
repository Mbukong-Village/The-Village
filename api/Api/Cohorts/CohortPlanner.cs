using Api.Journey;

namespace Api.Cohorts;

public record PlannerChild(int BirthYear, int BirthMonth);

// A Monthly community. Usable = active under the current setting and not archived.
public record PlannerCommunity(Guid Id, string Key, int SortOrder, bool Usable = true);

// The parent's existing row for a Monthly community (one per community).
public record PlannerMembership(Guid CommunityId, bool Current, bool OptedOut);

public record PlannedMove(Guid? From, Guid? To);

public record CohortPlan(
    IReadOnlyList<Guid> Add, IReadOnlyList<Guid> Reopen, IReadOnlyList<Guid> End, IReadOnlyList<PlannedMove> Moves)
{
    public bool IsEmpty => Add.Count == 0 && Reopen.Count == 0 && End.Count == 0;
}

// Pure: works out which Monthly communities a parent should be in, from their children's ages,
// and what has to change. No database, no clock of its own (the engine holds the clock).
public class CohortPlanner(AgeCalculationEngine engine, int highestMonth)
{
    // The Monthly community key for one child, or null if the child is outside every range (18+).
    public string? KeyFor(PlannerChild child)
    {
        AgeResult age;
        try { age = engine.Calculate(child.BirthYear, child.BirthMonth); }
        catch (ArgumentOutOfRangeException) { return null; }

        return age.AgeInMonths switch
        {
            null => "expecting",
            var m when m <= highestMonth => $"month-{m}",
            _ => CommunitySync.RangeKey(age.AgeRange.Key),
        };
    }

    public CohortPlan Plan(
        IEnumerable<PlannerChild> children,
        IReadOnlyCollection<PlannerCommunity> communities,
        IReadOnlyCollection<PlannerMembership> memberships)
    {
        var byKey = communities.Where(c => c.Usable).ToDictionary(c => c.Key);
        var byId = communities.ToDictionary(c => c.Id);
        var rows = memberships.ToDictionary(m => m.CommunityId);

        // Two children in the same community make one membership.
        var desired = children.Select(KeyFor)
            .Where(k => k is not null && byKey.ContainsKey(k))
            .Select(k => byKey[k!].Id)
            .ToHashSet();

        var add = desired.Where(id => !rows.ContainsKey(id)).ToList();
        // Never re-add a community the parent opted out of.
        var reopen = desired.Where(id => rows.TryGetValue(id, out var r) && !r.Current && !r.OptedOut).ToList();
        var end = rows.Values.Where(r => r.Current && !desired.Contains(r.CommunityId)).Select(r => r.CommunityId).ToList();

        return new CohortPlan(add, reopen, end, PairMoves(add.Concat(reopen), end, byId));
    }

    // Each new community is paired with the nearest lower community that ended in the same run
    // (children only get older), e.g. Month 6 → Month 7. Anything unpaired is a join or a leave.
    private static List<PlannedMove> PairMoves(
        IEnumerable<Guid> joined, IEnumerable<Guid> ended, IReadOnlyDictionary<Guid, PlannerCommunity> byId)
    {
        var left = ended.OrderBy(id => byId[id].SortOrder).ToList();
        var moves = new List<PlannedMove>();
        foreach (var to in joined.OrderBy(id => byId[id].SortOrder))
        {
            var from = left.LastOrDefault(id => byId[id].SortOrder < byId[to].SortOrder);
            if (from != Guid.Empty && left.Remove(from)) moves.Add(new(from, to));
            else moves.Add(new(null, to));
        }
        moves.AddRange(left.Select(id => new PlannedMove(id, null)));
        return moves;
    }
}
