using Api.Cohorts;
using Api.Communities;
using Api.Data.Entities;
using Api.Journey;
using Api.Tests.Infrastructure;

namespace Api.Tests;

// Pure unit tests of the join and leave rules: no database, no web server.
public class MembershipRulesTests
{
    private static readonly RuleCommunity Topic = new(CommunityKind.Topic, null, Archived: false);
    private static readonly RuleCommunity Month7 = new(CommunityKind.Monthly, "month-7", Archived: false);
    private static readonly IReadOnlySet<string> ChildIs7Months = new HashSet<string> { "month-7" };
    private static readonly IReadOnlySet<string> NoChildren = new HashSet<string>();

    private static readonly RuleMembership Current = new(Current: true, OptedOut: false);
    private static readonly RuleMembership Ended = new(Current: false, OptedOut: false);
    private static readonly RuleMembership OptedOut = new(Current: false, OptedOut: true);

    // ---- Join: Topic

    [Fact]
    public void Topic_IsJoinedAtOnce_ByAnyone_EvenWithoutChildren()
    {
        var d = MembershipRules.Join(Topic, row: null, NoChildren);

        Assert.Equal(new MembershipDecision(MembershipOutcome.Ok, MembershipAction.Insert, null, MembershipEventType.Joined), d);
    }

    [Fact]
    public void Topic_LeftEarlier_IsRejoinedOnTheSameRow()
    {
        var d = MembershipRules.Join(Topic, Ended, NoChildren);

        Assert.Equal(MembershipAction.Reopen, d.Action);
        Assert.Equal(MembershipEventType.Joined, d.Event);
        Assert.False(d.MonthlyMove);
    }

    [Theory]
    [MemberData(nameof(BothKinds))]
    public void JoiningTwice_ChangesNothing_AndRecordsNothing(RuleCommunity community)
    {
        Assert.Equal(MembershipDecision.Unchanged, MembershipRules.Join(community, Current, ChildIs7Months));
    }

    // ---- Join: Monthly

    [Fact]
    public void Monthly_MatchingAChild_IsJoined_WithAMoveNote()
    {
        var d = MembershipRules.Join(Month7, row: null, ChildIs7Months);

        Assert.Equal(new MembershipDecision(MembershipOutcome.Ok, MembershipAction.Insert, null, MembershipEventType.Joined, MonthlyMove: true), d);
    }

    [Fact]
    public void Monthly_ForAnotherAge_IsRefused()
    {
        var month8 = Month7 with { Key = "month-8" };

        Assert.Equal(MembershipOutcome.AgeMismatch, MembershipRules.Join(month8, null, ChildIs7Months).Outcome);
        Assert.Equal(MembershipOutcome.AgeMismatch, MembershipRules.Join(month8, OptedOut, ChildIs7Months).Outcome);
    }

    [Fact]
    public void Monthly_WithoutChildren_IsRefused_SoMentorsAndSpecialistsCanOnlyJoinTopics()
    {
        Assert.Equal(MembershipOutcome.AgeMismatch, MembershipRules.Join(Month7, null, NoChildren).Outcome);
    }

    [Fact]
    public void Monthly_RejoinAfterOptingOut_ClearsTheOptOut()
    {
        var d = MembershipRules.Join(Month7, OptedOut, ChildIs7Months);

        Assert.Equal(new MembershipDecision(MembershipOutcome.Ok, MembershipAction.Reopen, SetOptedOut: false, MembershipEventType.Joined, MonthlyMove: true), d);
    }

    [Fact]
    public void Monthly_RejoinWithoutAnOptOut_LeavesTheFlagAlone()
    {
        Assert.Null(MembershipRules.Join(Month7, Ended, ChildIs7Months).SetOptedOut);
    }

    // ---- Join: archived

    [Theory]
    [MemberData(nameof(BothKinds))]
    public void Archived_CannotBeJoined(RuleCommunity community)
    {
        var archived = community with { Archived = true };

        foreach (var row in new RuleMembership?[] { null, Ended, OptedOut })
            Assert.Equal(new MembershipDecision(MembershipOutcome.Archived), MembershipRules.Join(archived, row, ChildIs7Months));
    }

    // ---- Leave

    [Fact]
    public void Topic_Leave_EndsTheMembership_WithoutAnOptOut()
    {
        var d = MembershipRules.Leave(Topic, Current);

        Assert.Equal(new MembershipDecision(MembershipOutcome.Ok, MembershipAction.End, null, MembershipEventType.Left), d);
    }

    [Fact]
    public void Monthly_Leave_EndsIt_AndOptsOut()
    {
        var d = MembershipRules.Leave(Month7, Current);

        Assert.Equal(new MembershipDecision(MembershipOutcome.Ok, MembershipAction.End, SetOptedOut: true, MembershipEventType.Left, MonthlyMove: true), d);
    }

    [Theory]
    [MemberData(nameof(BothKinds))]
    public void LeavingWhatYouAreNotIn_IsNotAnError_AndRecordsNothing(RuleCommunity community)
    {
        foreach (var row in new RuleMembership?[] { null, Ended, OptedOut })
            Assert.Equal(MembershipDecision.Unchanged, MembershipRules.Leave(community, row));
    }

    // ---- Every change records exactly one event; no change records none

    [Fact]
    public void AnEventIsRecorded_ExactlyWhenSomethingChanges()
    {
        var decisions = new[]
        {
            MembershipRules.Join(Topic, null, NoChildren), MembershipRules.Join(Topic, Current, NoChildren),
            MembershipRules.Join(Month7, OptedOut, ChildIs7Months), MembershipRules.Join(Month7, null, NoChildren),
            MembershipRules.Leave(Topic, Current), MembershipRules.Leave(Topic, Ended),
            MembershipRules.Leave(Month7, Current), MembershipRules.Join(Topic with { Archived = true }, null, NoChildren),
        };

        Assert.All(decisions, d => Assert.Equal(d.Action != MembershipAction.None, d.Event is not null));
    }

    // ---- A Monthly opt-out survives the daily job

    [Fact]
    public void MonthlyOptOut_SurvivesTheDailyJobsPlanner()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 6, 15, 2, 0, 0, TimeSpan.Zero));
        var communities = CommunitySync.DesiredMonthly(35).Select(d => new PlannerCommunity(Guid.NewGuid(), d.Key, d.SortOrder)).ToList();
        var month7 = communities.Single(c => c.Key == "month-7").Id;
        var child = new PlannerChild(2025, 11); // 7 months on 15 June 2026

        var leave = MembershipRules.Leave(Month7, Current);
        var afterLeave = new PlannerMembership(month7, Current: false, OptedOut: leave.SetOptedOut!.Value);
        var plan = new CohortPlanner(new AgeCalculationEngine(clock), 35).Plan([child], communities, [afterLeave]);

        Assert.True(plan.IsEmpty); // not re-added, not moved: the job leaves the opt-out alone
    }

    public static TheoryData<RuleCommunity> BothKinds => new() { Topic, Month7 };
}
