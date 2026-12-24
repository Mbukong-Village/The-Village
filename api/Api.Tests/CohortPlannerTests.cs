using Api.Cohorts;
using Api.Journey;
using Api.Tests.Infrastructure;

namespace Api.Tests;

// Pure unit tests of the cohort planner with a fake clock: no database.
public class CohortPlannerTests
{
    private const int HighestMonth = 35;

    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 6, 15, 2, 0, 0, TimeSpan.Zero));
    private readonly Dictionary<string, PlannerCommunity> _communities =
        CommunitySync.DesiredMonthly(HighestMonth).ToDictionary(d => d.Key, d => new PlannerCommunity(Guid.NewGuid(), d.Key, d.SortOrder));

    private CohortPlanner Planner => new(new AgeCalculationEngine(_clock), HighestMonth);

    private Guid Id(string key) => _communities[key].Id;

    // A child `months` old on the fake clock's today; negative = due in the future.
    private PlannerChild Child(int months)
    {
        var today = _clock.GetUtcNow();
        var d = new DateOnly(today.Year, today.Month, 1).AddMonths(-months);
        return new PlannerChild(d.Year, d.Month);
    }

    private static PlannerMembership In(Guid id) => new(id, Current: true, OptedOut: false);

    private CohortPlan Plan(IEnumerable<PlannerChild> children, params PlannerMembership[] memberships) =>
        Planner.Plan(children, _communities.Values, memberships);

    [Fact]
    public void NewBaby_JoinsMonth0()
    {
        var plan = Plan([Child(0)]);

        Assert.Equal([Id("month-0")], plan.Add);
        Assert.Empty(plan.End);
        Assert.Equal([new PlannedMove(null, Id("month-0"))], plan.Moves);
    }

    [Fact]
    public void BabyBorn_MovesFromExpectingToMonth0()
    {
        var plan = Plan([Child(0)], In(Id("expecting")));

        Assert.Equal([Id("month-0")], plan.Add);
        Assert.Equal([Id("expecting")], plan.End);
        Assert.Equal([new PlannedMove(Id("expecting"), Id("month-0"))], plan.Moves);
    }

    [Fact]
    public void CrossingAMonthBoundary_MovesFromMonth6ToMonth7()
    {
        var child = Child(6);
        Assert.Empty(Plan([child], In(Id("month-6"))).Moves);   // still 6 months: nothing to do

        _clock.AdvanceMonths(1);                                 // the 1st of the next month has passed
        var plan = Plan([child], In(Id("month-6")));

        Assert.Equal([Id("month-7")], plan.Add);
        Assert.Equal([Id("month-6")], plan.End);
        Assert.Equal([new PlannedMove(Id("month-6"), Id("month-7"))], plan.Moves);
    }

    [Fact]
    public void LastMonthlyCommunity_MovesOnToTheRangeCommunity()
    {
        var plan = Plan([Child(36)], In(Id("month-35")));

        Assert.Equal([new PlannedMove(Id("month-35"), Id("range-3-5y"))], plan.Moves);
    }

    [Fact]
    public void TwoChildrenInTheSameCommunity_GiveOneMembership()
    {
        var plan = Plan([Child(4), Child(4)]);

        Assert.Equal([Id("month-4")], plan.Add);
    }

    [Fact]
    public void TwoChildrenInDifferentCommunities_GiveTwoMemberships()
    {
        var plan = Plan([Child(4), Child(50)]);

        Assert.Equal(new[] { Id("month-4"), Id("range-3-5y") }.Order(), plan.Add.Order());
        Assert.Empty(plan.End);
    }

    [Fact]
    public void OptedOutParent_IsNeverReAdded()
    {
        var plan = Plan([Child(7)], new PlannerMembership(Id("month-7"), Current: false, OptedOut: true));

        Assert.True(plan.IsEmpty);
        Assert.Empty(plan.Moves);
    }

    [Fact]
    public void OptingOutOfOneMonth_DoesNotBlockTheNext()
    {
        var child = Child(6);
        var optedOut = new PlannerMembership(Id("month-6"), Current: false, OptedOut: true);
        _clock.AdvanceMonths(1);

        var plan = Plan([child], optedOut);

        Assert.Equal([Id("month-7")], plan.Add);
    }

    [Fact]
    public void EighteenthBirthday_EndsTheMembershipAndAddsNothing()
    {
        var child = Child(215);
        Assert.True(Plan([child], In(Id("range-13-17y"))).IsEmpty);   // 17 years 11 months: still in

        _clock.AdvanceMonths(1);
        var plan = Plan([child], In(Id("range-13-17y")));

        Assert.Empty(plan.Add);
        Assert.Equal([Id("range-13-17y")], plan.End);
        Assert.Equal([new PlannedMove(Id("range-13-17y"), null)], plan.Moves);
    }

    [Fact]
    public void RemovedChild_EndsOnlyTheMembershipsItCaused()
    {
        // Two children were in Month 4 and 3–5 years; the 3–5 year old was removed.
        var plan = Plan([Child(4)], In(Id("month-4")), In(Id("range-3-5y")));

        Assert.Empty(plan.Add);
        Assert.Equal([Id("range-3-5y")], plan.End);
    }

    [Fact]
    public void LeftCommunity_IsReopenedWhenASiblingReachesIt()
    {
        var plan = Plan([Child(7)], new PlannerMembership(Id("month-7"), Current: false, OptedOut: false));

        Assert.Empty(plan.Add);
        Assert.Equal([Id("month-7")], plan.Reopen);
    }

    [Fact]
    public void PlanningAgainAfterApplying_ChangesNothing()
    {
        var children = new[] { Child(6), Child(30), Child(-2) };
        var first = Plan(children, In(Id("month-5")));

        var after = first.Add.Concat(first.Reopen).Select(In)
            .Append(new PlannerMembership(Id("month-5"), Current: false, OptedOut: false)).ToArray();
        var second = Plan(children, after);

        Assert.False(first.IsEmpty);
        Assert.True(second.IsEmpty);
        Assert.Empty(second.Moves);
    }

    [Fact]
    public void InactiveCommunities_AreNotUsed()
    {
        // With HighestMonth 23, a 30-month-old belongs to the 12–35 months range community instead.
        var communities = CommunitySync.DesiredMonthly(23).Select(d => new PlannerCommunity(Guid.NewGuid(), d.Key, d.SortOrder)).ToList();
        var planner = new CohortPlanner(new AgeCalculationEngine(_clock), 23);

        var plan = planner.Plan([Child(30)], communities, []);

        Assert.Equal([communities.Single(c => c.Key == "range-12-35m").Id], plan.Add);
    }
}
