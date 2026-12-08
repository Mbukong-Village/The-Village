using Api.Data.Entities;

namespace Api.Data;

// Seed data for the journey: one stage per age range in SPEC.md, three milestones each.
// PLACEHOLDER CONTENT: every summary, title and description below starts with "[PLACEHOLDER]"
// and is to be replaced by the content team. Change the text here and add a migration.
// Keep the IDs fixed: migrations rely on them.
public static class JourneySeed
{
    public const string Marker = "[PLACEHOLDER]";

    public static readonly JourneyStage[] Stages =
    [
        Stage(1, "Expecting", null, null),
        Stage(2, "0–11 months", 0, 11),
        Stage(3, "12–35 months", 12, 35),
        Stage(4, "3–5 years", 36, 71),
        Stage(5, "6–8 years", 72, 107),
        Stage(6, "9–12 years", 108, 155),
        Stage(7, "13–17 years", 156, 215),
    ];

    // Milestone IDs are stageId * 10 + 1..3, so each stage has room for more.
    public static readonly JourneyMilestone[] Milestones =
        Stages.SelectMany(s => Enumerable.Range(1, 3).Select(n => new JourneyMilestone
        {
            Id = s.Id * 10 + n,
            StageId = s.Id,
            Title = $"{Marker} {s.Name} milestone {n}",
            Description = $"{Marker} Short description of milestone {n} for the {s.Name} stage.",
        })).ToArray();

    private static JourneyStage Stage(int id, string name, int? minMonths, int? maxMonths) => new()
    {
        Id = id,
        Name = name,
        MinAgeMonths = minMonths,
        MaxAgeMonths = maxMonths,
        Summary = $"{Marker} Summary of the {name} stage.",
    };
}
