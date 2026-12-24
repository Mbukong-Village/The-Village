using Api.Data.Entities;

namespace Api.Communities;

// What the rules need to know about a community.
public record RuleCommunity(CommunityKind Kind, string? Key, bool Archived);

// The user's existing row for that community, if any (one per user and community).
public record RuleMembership(bool Current, bool OptedOut);

public enum MembershipAction { None, Insert, Reopen, End }

// What to do. Outcome is Ok when the request is allowed (even if nothing changes).
// SetOptedOut: null leaves the flag alone. Event: the membership event to record, if anything changed.
// MonthlyMove: also record a Monthly move note (for /family/groups).
public record MembershipDecision(
    MembershipOutcome Outcome, MembershipAction Action = MembershipAction.None, bool? SetOptedOut = null,
    MembershipEventType? Event = null, bool MonthlyMove = false)
{
    public static readonly MembershipDecision Unchanged = new(MembershipOutcome.Ok);
}

// Pure: the join and leave rules (SPEC.md Sprint 3, Stories 22–24). No database, no clock.
// Anyone signed in may join a Topic community (Parents, Mentors, Specialists); a Monthly community
// needs a child of that age, which only parents have.
public static class MembershipRules
{
    // monthlyKeys: the Monthly communities the user's children match today (empty without children).
    public static MembershipDecision Join(RuleCommunity community, RuleMembership? row, IReadOnlySet<string> monthlyKeys)
    {
        if (community.Archived) return new(MembershipOutcome.Archived);
        if (row is { Current: true }) return MembershipDecision.Unchanged;   // joining twice changes nothing

        var monthly = community.Kind == CommunityKind.Monthly;
        if (monthly && (community.Key is null || !monthlyKeys.Contains(community.Key)))
            return new(MembershipOutcome.AgeMismatch);

        return new(
            MembershipOutcome.Ok,
            row is null ? MembershipAction.Insert : MembershipAction.Reopen,
            SetOptedOut: row is { OptedOut: true } ? false : null,   // rejoining clears an opt-out
            Event: MembershipEventType.Joined,
            MonthlyMove: monthly);
    }

    public static MembershipDecision Leave(RuleCommunity community, RuleMembership? row)
    {
        if (row is not { Current: true }) return MembershipDecision.Unchanged; // not a member: nothing to do

        var monthly = community.Kind == CommunityKind.Monthly;
        return new(
            MembershipOutcome.Ok,
            MembershipAction.End,
            SetOptedOut: monthly ? true : null,   // so the daily job doesn't add it back
            Event: MembershipEventType.Left,
            MonthlyMove: monthly);
    }
}
