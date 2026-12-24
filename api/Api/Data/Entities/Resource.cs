using NpgsqlTypes;

namespace Api.Data.Entities;

public enum ResourceStatus { Draft, Reviewed, Archived }

// A reviewed link worth reading (SPEC.md Sprint 11, "Resources"): our summary of an outside source.
// Only Reviewed resources are in the search index (the filtered index on Search), so Drafts and Archived
// ones can't be found. Editing a Reviewed resource puts it back to Draft and clears the review.
public class Resource
{
    public const int MaxTitleLength = 120;
    public const int MaxSummaryLength = 1000;
    public const int MaxSourceNameLength = 100;
    public const int MaxSourceUrlLength = 500;
    public const int MaxReviewerNameLength = 100;

    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string SourceName { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    // Sprint 2 age range codes ("0-11m") and topic codes ("sleep"); checked in code.
    public string[] AgeRanges { get; set; } = [];
    public string[] Topics { get; set; } = [];
    public ResourceStatus Status { get; set; } = ResourceStatus.Draft;
    // The named, qualified person who checked it, and when. Set only by a review.
    public string? ReviewerName { get; set; }
    public DateOnly? ReviewedOn { get; set; }
    // The Admin who marked it reviewed (null if that account is deleted).
    public Guid? ReviewedBy { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    // Kept by the database: title (weight A), topics (B), summary (C), English word forms.
    public NpgsqlTsVector Search { get; set; } = null!;
}
