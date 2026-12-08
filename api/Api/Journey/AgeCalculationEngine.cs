using Api.Data;

namespace Api.Journey;

public record AgeRange(string Key, string Label);

public record JourneyStageRef(int Id, string Name);

public record AgeRangeDefinition(string Key, string Label, int? MinMonths, int? MaxMonths, int StageId);

// AgeInMonths is null while expecting.
public record AgeResult(int? AgeInMonths, string Label, AgeRange AgeRange, JourneyStageRef JourneyStage);

// Works out a child's age, age range and journey stage from their birth month (or due month).
// Pure: no database access; "today" comes from the injected TimeProvider, in UTC.
public class AgeCalculationEngine(TimeProvider time)
{
    public const int MaxAgeMonths = 215;      // 17 years 11 months; 18 and older is rejected
    public const int MaxMonthsAhead = 9;      // due dates further ahead are rejected

    // Age ranges from SPEC.md, in order, with the journey stage covering the same months.
    // Months are inclusive; Expecting has none.
    public static readonly IReadOnlyList<AgeRangeDefinition> AgeRanges =
    [
        new("expecting", "Expecting", null, null, StageId: 1),
        new("0-11m", "0–11 months", 0, 11, StageId: 2),
        new("12-35m", "12–35 months", 12, 35, StageId: 3),
        new("3-5y", "3–5 years", 36, 71, StageId: 4),
        new("6-8y", "6–8 years", 72, 107, StageId: 5),
        new("9-12y", "9–12 years", 108, 155, StageId: 6),
        new("13-17y", "13–17 years", 156, 215, StageId: 7),
    ];

    private static readonly Dictionary<int, AgeRange> RangesByStageId =
        AgeRanges.ToDictionary(r => r.StageId, r => new AgeRange(r.Key, r.Label));

    public AgeResult Calculate(int birthYear, int birthMonth)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(birthMonth, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(birthMonth, 12);

        var today = time.GetUtcNow().UtcDateTime;
        var months = (today.Year - birthYear) * 12 + (today.Month - birthMonth);

        if (months > MaxAgeMonths)
            throw new ArgumentOutOfRangeException(nameof(birthYear), "The child must be under 18.");
        if (months < -MaxMonthsAhead)
            throw new ArgumentOutOfRangeException(nameof(birthYear),
                $"A due date can be at most {MaxMonthsAhead} months ahead.");

        // A due month in the future means Expecting; this month or earlier counts as born.
        var stage = months < 0
            ? JourneySeed.Stages.Single(s => s.MinAgeMonths is null)
            : JourneySeed.Stages.Single(s => s.MinAgeMonths <= months && months <= s.MaxAgeMonths);

        return new AgeResult(
            months < 0 ? null : months,
            months < 0 ? "Expecting" : Label(months),
            RangesByStageId[stage.Id],
            new JourneyStageRef(stage.Id, stage.Name));
    }

    // "0 months", "1 month", "1 year", "2 years 3 months".
    private static string Label(int months)
    {
        var (years, rest) = (months / 12, months % 12);
        string Unit(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
        return years == 0 ? Unit(rest, "month")
            : rest == 0 ? Unit(years, "year")
            : $"{Unit(years, "year")} {Unit(rest, "month")}";
    }
}
