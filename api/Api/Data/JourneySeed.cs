using Api.Data.Entities;

namespace Api.Data;

// Seed data for the journey: one stage per age range in SPEC.md, one milestone each. A first draft
// for the content team to check (general guidance, not medical advice); the web stub
// (packages/client/src/api/stubFamilyApi.ts) has the same text. Change the text here and add a
// migration. Keep the IDs fixed: migrations rely on them.
public static class JourneySeed
{
    // What the first drafts of the seeded text started with; tests check none is left.
    public const string Marker = "[PLACEHOLDER]";

    private const string OwnPace = "Every child develops at their own pace. If you're worried, talk to your health visitor or doctor.";

    private static readonly (int Id, string Name, int? Min, int? Max, string Summary, string Title, string Description)[] Content =
    [
        (1, "Expecting", null, null,
            "Your baby is on the way. Rest when you can, go to your antenatal checkups, and get ready together at a pace that suits your family.",
            "Getting ready for birth",
            "Many families make a simple birth plan, pack a hospital bag, and sort out a car seat and a safe place for the baby to sleep. Ask your midwife or doctor about anything you're unsure of."),
        (2, "0–11 months", 0, 11,
            "The first year brings huge change: feeding, sleeping and getting to know each other. Lean on your village and your health visitor along the way.",
            "Rolling, sitting and first sounds",
            $"Many babies roll over by around 6 months, sit without support by around 9 months, and babble sounds like \"ba\" and \"da\". {OwnPace}"),
        (3, "12–35 months", 12, 35,
            "Toddlers are on the move, learning words and testing limits. Simple routines, plenty of talking and patience with big feelings help them feel safe.",
            "Walking and first words",
            $"Most children walk by around 18 months and say a few words, then begin putting two words together, like \"more milk\", by around 2 years. {OwnPace}"),
        (4, "3–5 years", 36, 71,
            "Preschoolers are curious, chatty and learning to play with others. Play, stories and steady routines help them get ready for school.",
            "Playing and talking with others",
            $"Many children this age take turns in games, speak in full sentences, and can dress themselves with a little help. {OwnPace}"),
        (5, "6–8 years", 72, 107,
            "School becomes a big part of life. Children are reading, making friends and wanting more independence, while still needing you close.",
            "Reading and growing friendships",
            "Many children start reading on their own and form closer friendships. Reading together and asking about their day help them build confidence."),
        (6, "9–12 years", 108, 155,
            "Children grow more independent and friendships matter more. The first signs of puberty may appear, so keep conversations open and honest.",
            "Getting ready for puberty",
            "Puberty often starts between about 8 and 13 for girls and 9 and 14 for boys. Talking early and simply about body changes helps children feel prepared rather than worried."),
        (7, "13–17 years", 156, 215,
            "Teenagers are working out who they are. They need more privacy and independence, and still need to know you're there for them.",
            "Growing independence",
            "Teens take on more responsibility, from schoolwork to their own choices online and with friends. Agree boundaries together, keep talking, and look out for changes in mood or sleep that last."),
    ];

    public static readonly JourneyStage[] Stages = Content.Select(c => new JourneyStage
    {
        Id = c.Id, Name = c.Name, MinAgeMonths = c.Min, MaxAgeMonths = c.Max, Summary = c.Summary,
    }).ToArray();

    // Milestone IDs are stageId * 10 + n, so each stage has room for more.
    public static readonly JourneyMilestone[] Milestones = Content.Select(c => new JourneyMilestone
    {
        Id = c.Id * 10 + 1, StageId = c.Id, Title = c.Title, Description = c.Description,
    }).ToArray();
}
