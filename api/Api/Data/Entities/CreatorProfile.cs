namespace Api.Data.Entities;

// A creator's public profile (SPEC.md Sprint 5, "Creator profiles and My videos"): one per person, made
// the first time they write a bio. The bio is screened; a flagged one is shown only to its creator until
// changed. The bio is never logged.
public class CreatorProfile
{
    public const int MaxBioLength = 200;

    public Guid UserId { get; set; }
    public string? Bio { get; set; }
    // Screening flagged the bio: only the creator sees it ("waiting for review").
    public bool BioPendingReview { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

// A video service copy that still has to be deleted, because the service was down when its account was
// deleted. The daily video cleanup retries until it's gone. Holds the service's id only: no person,
// no file path.
public class PendingProviderDeletion
{
    public Guid Id { get; set; }
    public string ProviderVideoId { get; set; } = "";
    public DateTimeOffset RequestedAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? LastTriedAt { get; set; }
}
