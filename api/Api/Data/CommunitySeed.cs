using Api.Data.Entities;

namespace Api.Data;

// Seed data: the first Topic communities, each tagged with the age ranges it suits.
// PLACEHOLDER CONTENT: every description below starts with "[PLACEHOLDER]" and is to be replaced
// by the content team. Change the text here and add a migration. Admins can also edit them later.
// Keep the IDs fixed: migrations rely on them.
public static class CommunitySeed
{
    public const string Marker = JourneySeed.Marker;

    private static readonly string[] AllAges = ["expecting", "0-11m", "12-35m", "3-5y", "6-8y", "9-12y", "13-17y"];
    private static readonly string[] Early = ["expecting", "0-11m", "12-35m", "3-5y"];

    private static readonly (int N, string Name, string Description, string[] Ages)[] Topics =
    [
        (1, "Sleep", "Naps, night waking, routines and getting some rest yourself.", Early),
        (2, "Feeding and Nutrition", "Breast, bottle, first foods and fussy eaters.", Early),
        (3, "Potty Training", "Getting ready, accidents and what worked for other families.", ["12-35m", "3-5y"]),
        (4, "Working Parents", "Childcare, going back to work and balancing it all.", AllAges),
        (5, "Starting School", "Getting ready for school and the first year.", ["3-5y", "6-8y"]),
        (6, "Screen Time", "Phones, tablets and TV: how much, when and what.", ["12-35m", "3-5y", "6-8y", "9-12y", "13-17y"]),
        (7, "Health and Wellbeing", "Everyday health questions, checkups and growing well.", AllAges),
        (8, "Parent Self-care", "Looking after yourself while you look after them.", AllAges),
    ];

    // Fixed creation time so the seed never changes between migrations.
    private static readonly DateTimeOffset SeededAt = new(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);

    // IDs 7e57c0de-0000-4000-8000-00000000000N, N = 1..8.
    public static Guid IdFor(int n) => Guid.Parse($"7e57c0de-0000-4000-8000-{n:D12}");

    public static readonly Community[] Communities = Topics.Select(t => new Community
    {
        Id = IdFor(t.N),
        Name = t.Name,
        Description = $"{Marker} {t.Description}",
        Kind = CommunityKind.Topic,
        SortOrder = t.N,
        IsActive = true,
        CreatedAt = SeededAt,
    }).ToArray();

    public static readonly CommunityAgeRange[] AgeRanges = Topics
        .SelectMany(t => t.Ages.Select(a => new CommunityAgeRange { CommunityId = IdFor(t.N), AgeRangeCode = a }))
        .ToArray();
}
