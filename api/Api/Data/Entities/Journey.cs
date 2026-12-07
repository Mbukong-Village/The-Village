namespace Api.Data.Entities;

// One stage per age range in SPEC.md. Ages are inclusive; both are null for Expecting.
public class JourneyStage
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int? MinAgeMonths { get; set; }
    public int? MaxAgeMonths { get; set; }
    public string Summary { get; set; } = "";

    public ICollection<JourneyMilestone> Milestones { get; set; } = [];
}

public class JourneyMilestone
{
    public int Id { get; set; }
    public int StageId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    public JourneyStage Stage { get; set; } = null!;
}
