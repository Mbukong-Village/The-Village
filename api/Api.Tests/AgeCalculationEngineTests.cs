using Api.Journey;

namespace Api.Tests;

// Pure unit tests: no database, no web host. "Today" is fixed at 15 June 2026 (UTC).
public class AgeCalculationEngineTests
{
    private static readonly DateTimeOffset Today = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly AgeCalculationEngine Engine = new(new FixedClock(Today));

    // Birth (or due) year and month for a child who is `months` old today; negative = due in the future.
    private static (int Year, int Month) BornMonthsAgo(int months)
    {
        var d = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-months);
        return (d.Year, d.Month);
    }

    // First and last month of every age range, plus due dates.
    public static TheoryData<int, string, int, string> Ranges => new()
    {
        // months, age range key, journey stage id, label
        { -9,  "expecting", 1, "Expecting" },      // furthest allowed due date
        { -1,  "expecting", 1, "Expecting" },      // due next month
        { 0,   "0-11m",     2, "0 months" },       // born this month
        { 11,  "0-11m",     2, "11 months" },
        { 12,  "12-35m",    3, "1 year" },
        { 35,  "12-35m",    3, "2 years 11 months" },
        { 36,  "3-5y",      4, "3 years" },
        { 71,  "3-5y",      4, "5 years 11 months" },
        { 72,  "6-8y",      5, "6 years" },
        { 107, "6-8y",      5, "8 years 11 months" },
        { 108, "9-12y",     6, "9 years" },
        { 155, "9-12y",     6, "12 years 11 months" },
        { 156, "13-17y",    7, "13 years" },
        { 215, "13-17y",    7, "17 years 11 months" },
    };

    [Theory]
    [MemberData(nameof(Ranges))]
    public void Calculate_PlacesEachBoundaryInTheRightRange(int months, string rangeKey, int stageId, string label)
    {
        var (year, month) = BornMonthsAgo(months);

        var result = Engine.Calculate(year, month);

        Assert.Equal(rangeKey, result.AgeRange.Key);
        Assert.Equal(stageId, result.JourneyStage.Id);
        Assert.Equal(label, result.Label);
        Assert.Equal(months < 0 ? null : months, result.AgeInMonths);
    }

    [Theory]
    [InlineData(1, "1 month")]
    [InlineData(2, "2 months")]
    [InlineData(13, "1 year 1 month")]
    [InlineData(27, "2 years 3 months")]
    public void Calculate_FormatsLabels(int months, string label)
    {
        var (year, month) = BornMonthsAgo(months);

        Assert.Equal(label, Engine.Calculate(year, month).Label);
    }

    [Theory]
    [InlineData(216)]   // 18th birthday month
    [InlineData(300)]   // well over 18
    [InlineData(-10)]   // due more than 9 months ahead
    public void Calculate_RejectsOutOfRange(int months)
    {
        var (year, month) = BornMonthsAgo(months);

        Assert.Throws<ArgumentOutOfRangeException>(() => Engine.Calculate(year, month));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void Calculate_RejectsInvalidMonth(int month)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Engine.Calculate(2025, month));
    }

    [Fact]
    public void Calculate_UsesTheUtcDate()
    {
        // 23:30 on 31 May in New York is already 1 June in UTC, so a June baby is 0 months, not Expecting.
        var engine = new AgeCalculationEngine(
            new FixedClock(new DateTimeOffset(2026, 5, 31, 23, 30, 0, TimeSpan.FromHours(-4))));

        Assert.Equal(0, engine.Calculate(2026, 6).AgeInMonths);
    }
}
