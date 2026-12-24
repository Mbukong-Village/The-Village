using Api.Cohorts;
using Api.Data;
using Api.Data.Entities;
using Api.Journey;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Api.Communities;

// A community as a member sees it. Never members, user ids or child details: only a count,
// and the viewer's own status. Archived communities are never returned (they are "not found").
public record CommunityView(
    Guid Id, string Name, string? Description, string Kind, IReadOnlyList<string> AgeRanges, int MemberCount,
    bool IsMember, string MyStatus, string? AgeLabel, DateTimeOffset CreatedAt);

public record CommunityPage(int Page, int PageSize, int Total, IReadOnlyList<CommunityView> Items);

public enum MembershipOutcome { Ok, NotFound, AgeMismatch, Archived }

public record MembershipResult(MembershipOutcome Outcome, CommunityView? View = null);

public static class MyStatus
{
    public const string Member = "member";
    public const string OptedOut = "optedOut";
    public const string CanJoin = "canJoin";
    public const string NotEligible = "notEligible";
}

// Browsing, search, detail, "mine" and suggestions (SPEC.md Sprint 3, Stories 18–21 and 25), and
// joining and leaving (Stories 22–24). Parents see every community; Mentors and Specialists (no
// children, so no Monthly community could be theirs) see Topic communities only.
public class CommunityService(
    AppDbContext db, AgeCalculationEngine engine, IOptions<CohortSettings> settings, CohortService cohorts,
    TimeProvider time, ILogger<CommunityService> log)
{
    public const int SuggestedTopics = 6;

    // Sorts "Month 2" before "Month 10" (ICU numeric collation, created by a migration).
    public const string NaturalCollation = "natural_sort";

    // What the viewer brings: whether they are a Parent, the Monthly communities and age ranges their
    // children match now, and their own membership rows (current or not, opted out or not).
    public record Viewer(
        Guid UserId, bool IsParent, IReadOnlySet<string> MonthlyKeys, IReadOnlySet<string> AgeRangeCodes,
        IReadOnlyDictionary<Guid, (bool Current, bool OptedOut)> Rows);

    public async Task<Viewer> ViewerAsync(Guid userId, CancellationToken ct = default, bool reconcile = true)
    {
        // From the database, not the sign-in cookie, so a role change applies at once.
        var isParent = await db.UserRoles.AnyAsync(ur => ur.UserId == userId &&
            db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Role.Parent), ct);
        var familyId = await db.Families.Where(f => f.OwnerUserId == userId).Select(f => (Guid?)f.Id).SingleOrDefaultAsync(ct);
        var children = new List<PlannerChild>();
        if (familyId is { } id)
        {
            // Bring Monthly memberships up to date first, so "member" is right before tonight's run.
            if (reconcile) await cohorts.ReconcileAsync(id, ct);
            children = await db.Children.Where(c => c.FamilyId == id)
                .Select(c => new PlannerChild(c.BirthYear, c.BirthMonth)).ToListAsync(ct);
        }

        var planner = new CohortPlanner(engine, settings.Value.HighestMonth);
        var keys = children.Select(planner.KeyFor).OfType<string>().ToHashSet();
        var codes = new HashSet<string>();
        foreach (var c in children)
        {
            try { codes.Add(engine.Calculate(c.BirthYear, c.BirthMonth).AgeRange.Key); }
            catch (ArgumentOutOfRangeException) { } // 18 or older: matches nothing
        }

        var rows = await db.CommunityMemberships.AsNoTracking().Where(m => m.UserId == userId)
            .ToDictionaryAsync(m => m.CommunityId, m => (m.LeftAt == null, m.OptedOut), ct);
        return new Viewer(userId, isParent, keys, codes, rows);
    }

    // Hidden everywhere: archived communities, Monthly ones the current Cohorts:HighestMonth doesn't
    // use, and for non-parents every Monthly community.
    private IQueryable<Community> Visible(Viewer viewer) =>
        db.Communities.AsNoTracking().Include(c => c.AgeRanges)
            .Where(c => c.IsActive && c.ArchivedAt == null && (viewer.IsParent || c.Kind == CommunityKind.Topic));

    public async Task<CommunityPage> BrowseAsync(
        Viewer viewer, CommunityKind? kind, string? search, string? ageRange, int page, int pageSize,
        CancellationToken ct = default)
    {
        var query = Visible(viewer);
        if (kind is { } k) query = query.Where(c => c.Kind == k);

        if (!string.IsNullOrEmpty(search))
        {
            var pattern = $"%{EscapeLike(search)}%";
            query = query.Where(c => EF.Functions.ILike(c.Name, pattern, @"\")
                || (c.Description != null && EF.Functions.ILike(c.Description, pattern, @"\")));
        }

        // Topic communities match by tag; Monthly ones by the months they cover.
        if (ageRange is not null)
        {
            var range = AgeCalculationEngine.AgeRanges.Single(r => r.Key == ageRange);
            if (range.MinMonths is not { } min || range.MaxMonths is not { } max)
                query = query.Where(c => c.Kind == CommunityKind.Topic
                    ? c.AgeRanges.Any(r => r.AgeRangeCode == ageRange)
                    : c.Key == "expecting");
            else
                query = query.Where(c => c.Kind == CommunityKind.Topic
                    ? c.AgeRanges.Any(r => r.AgeRangeCode == ageRange)
                    : c.MonthNumber >= min && c.MonthNumber <= max);
        }

        var total = await query.CountAsync(ct);
        // By name, numbers in number order: "Month 2" before "Month 10".
        var items = await query
            .OrderBy(c => EF.Functions.Collate(c.Name, NaturalCollation)).ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        return new CommunityPage(page, pageSize, total, await ViewsAsync(items, viewer, ct));
    }

    public async Task<CommunityView?> GetAsync(Viewer viewer, Guid id, CancellationToken ct = default)
    {
        var community = await Visible(viewer).SingleOrDefaultAsync(c => c.Id == id, ct);
        return community is null ? null : (await ViewsAsync([community], viewer, ct))[0];
    }

    // GET /communities/mine: every community the viewer is in now. Monthly first, youngest first,
    // then Topic by name.
    public async Task<IReadOnlyList<CommunityView>> MineAsync(Viewer viewer, CancellationToken ct = default)
    {
        var ids = viewer.Rows.Where(r => r.Value.Current).Select(r => r.Key).ToList();
        var communities = await Visible(viewer).Where(c => ids.Contains(c.Id))
            .OrderBy(c => c.Kind != CommunityKind.Monthly).ThenBy(c => c.Kind == CommunityKind.Monthly ? c.SortOrder : 0)
            .ThenBy(c => EF.Functions.Collate(c.Name, NaturalCollation))
            .ToListAsync(ct);
        return await ViewsAsync(communities, viewer, ct);
    }

    // "Suggested for you": Topic communities tagged with the age range of any of the viewer's
    // children, that the viewer is not in; the most members first, at most 6. No children: none.
    public async Task<IReadOnlyList<CommunityView>> SuggestedAsync(Viewer viewer, CancellationToken ct = default)
    {
        var codes = viewer.AgeRangeCodes.ToList();
        if (codes.Count == 0) return [];
        var current = viewer.Rows.Where(r => r.Value.Current).Select(r => r.Key).ToList();
        var topics = await Visible(viewer)
            .Where(c => c.Kind == CommunityKind.Topic && !current.Contains(c.Id) && c.AgeRanges.Any(r => codes.Contains(r.AgeRangeCode)))
            .ToListAsync(ct);
        return (await ViewsAsync(topics, viewer, ct))
            .OrderByDescending(v => v.MemberCount).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .Take(SuggestedTopics).ToList();
    }

    // POST /communities/{id}/join and /leave: MembershipRules decides, this applies the decision.
    public Task<MembershipResult> JoinAsync(Guid userId, Guid communityId, CancellationToken ct = default) =>
        WithRetryAsync(userId, communityId, ct, (viewer, c, row) =>
            MembershipRules.Join(ToRule(c), ToRule(row), viewer.MonthlyKeys));

    public Task<MembershipResult> LeaveAsync(Guid userId, Guid communityId, CancellationToken ct = default) =>
        WithRetryAsync(userId, communityId, ct, (_, c, row) => MembershipRules.Leave(ToRule(c), ToRule(row)));

    private static RuleCommunity ToRule(Community c) => new(c.Kind, c.Key, c.IsArchived);
    private static RuleMembership? ToRule(CommunityMembership? m) => m is null ? null : new(m.LeftAt is null, m.OptedOut);

    private void Apply(MembershipDecision d, Guid userId, Community c, CommunityMembership? row, DateTimeOffset now)
    {
        switch (d.Action)
        {
            case MembershipAction.Insert:
                row = new CommunityMembership
                {
                    Id = Guid.NewGuid(), UserId = userId, CommunityId = c.Id, JoinedAt = now, Source = MembershipSource.Joined,
                };
                db.CommunityMemberships.Add(row);
                break;
            case MembershipAction.Reopen:
                row!.LeftAt = null;
                row.JoinedAt = now;
                row.Source = MembershipSource.Joined;
                break;
            case MembershipAction.End:
                row!.LeftAt = now;
                break;
            default:
                return;
        }
        if (d.SetOptedOut is { } optedOut) row.OptedOut = optedOut;
        if (d.MonthlyMove)
            RecordMove(userId, from: d.Action == MembershipAction.End ? c.Id : null,
                to: d.Action == MembershipAction.End ? null : c.Id, now);
        if (d.Event is { } type)
            db.CommunityMembershipEvents.Add(MembershipEvents.New(userId, c.Id, type, MembershipEventCause.Manual, now));
    }

    private delegate MembershipDecision MembershipChange(Viewer viewer, Community community, CommunityMembership? row);

    // Loads the community and the user's row, applies the change and saves. Two requests at once
    // (a double tap, or the daily job) can collide on the unique (user, community) index or the row
    // version; the loser reloads and tries again, and then usually finds nothing left to do.
    private async Task<MembershipResult> WithRetryAsync(
        Guid userId, Guid communityId, CancellationToken ct, MembershipChange change)
    {
        var viewer = await ViewerAsync(userId, ct);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Archived, unused, or (for non-parents) Monthly: "not found", as everywhere else.
                var community = await Visible(viewer).SingleOrDefaultAsync(c => c.Id == communityId, ct);
                if (community is null) return new(MembershipOutcome.NotFound);
                var row = await db.CommunityMemberships
                    .SingleOrDefaultAsync(m => m.UserId == userId && m.CommunityId == communityId, ct);

                var decision = change(viewer, community, row);
                if (decision.Outcome != MembershipOutcome.Ok) return new(decision.Outcome);
                Apply(decision, userId, community, row, time.GetUtcNow());
                await db.SaveChangesAsync(ct);

                var after = await ViewerAsync(userId, ct, reconcile: false);
                return new(MembershipOutcome.Ok, await GetAsync(after, communityId, ct));
            }
            catch (DbUpdateException e) when (attempt < 3 && (e is DbUpdateConcurrencyException ||
                e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }))
            {
                log.LogInformation("Membership change for community {CommunityId} lost a race (attempt {Attempt}); retrying",
                    communityId, attempt);
                db.ChangeTracker.Clear();
            }
        }
    }

    private void RecordMove(Guid userId, Guid? from, Guid? to, DateTimeOffset now) =>
        db.CohortMoveEvents.Add(new CohortMoveEvent
        {
            Id = Guid.NewGuid(), UserId = userId, FromCommunityId = from, ToCommunityId = to,
            MovedOn = DateOnly.FromDateTime(now.UtcDateTime), CreatedAt = now,
        });

    private async Task<List<CommunityView>> ViewsAsync(List<Community> communities, Viewer viewer, CancellationToken ct)
    {
        var ids = communities.Select(c => c.Id).ToList();
        var counts = await db.CommunityMemberships
            .Where(m => ids.Contains(m.CommunityId) && m.LeftAt == null)
            .GroupBy(m => m.CommunityId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        return communities.Select(c =>
        {
            var status = StatusFor(c, viewer);
            return new CommunityView(
                c.Id, c.Name, c.Description, c.Kind.ToString().ToLowerInvariant(),
                c.AgeRanges.Select(r => r.AgeRangeCode).OrderBy(AgeRangeOrder).ToList(),
                counts.GetValueOrDefault(c.Id), status == MyStatus.Member, status, AgeLabelFor(c), c.CreatedAt);
        }).ToList();
    }

    public static string StatusFor(Community c, Viewer viewer)
    {
        viewer.Rows.TryGetValue(c.Id, out var row);
        if (row.Current) return MyStatus.Member;
        if (c.IsArchived) return MyStatus.NotEligible; // archived communities can't be joined
        if (c.Kind == CommunityKind.Topic) return MyStatus.CanJoin;
        // Monthly: only while one of the viewer's children is that age.
        if (c.Key is null || !viewer.MonthlyKeys.Contains(c.Key)) return MyStatus.NotEligible;
        return row.OptedOut ? MyStatus.OptedOut : MyStatus.CanJoin;
    }

    // "Expecting", "7 months", or the range label ("3–5 years"); null for Topic communities.
    public static string? AgeLabelFor(Community c) => c.Kind != CommunityKind.Monthly ? null
        : c.Key == "expecting" ? "Expecting"
        : c.Key?.StartsWith("range-") == true ? c.Name
        : c.MonthNumber is { } m ? AgeCalculationEngine.Label(m) : null;

    private static int AgeRangeOrder(string code)
    {
        for (var i = 0; i < AgeCalculationEngine.AgeRanges.Count; i++)
            if (AgeCalculationEngine.AgeRanges[i].Key == code) return i;
        return int.MaxValue;
    }

    private static string EscapeLike(string s) => s.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
