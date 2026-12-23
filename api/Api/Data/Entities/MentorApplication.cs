namespace Api.Data.Entities;

// Sprint 7 (SPEC.md): applying to be a Mentor, and the Admin review. Replaces role_requests for Mentors.

public enum MentorApplicationStatus { Submitted, InReview, Approved, Rejected, Suspended }

// The Mentor code of conduct; the highest version is current (like the house rules).
public class CodeOfConductVersion
{
    public int Version { get; set; }
    public string Text { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
}

// One application. A person has at most one open one (Submitted, InReview, Approved or Suspended).
public class MentorApplication
{
    public const int MaxStatementLength = 2000;

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public MentorApplicationStatus Status { get; set; }
    // The applicant's own words; shown only to Admins. Never logged.
    public string Statement { get; set; } = "";
    public int CodeOfConductVersion { get; set; }
    public DateTimeOffset CodeOfConductAcceptedAt { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    // When it was approved or rejected (the latest decision).
    public DateTimeOffset? DecidedAt { get; set; }
    // When the daily job deleted the references (90 days after a final decision).
    public DateTimeOffset? ReferencesDeletedAt { get; set; }
}

// A referee's contact details: someone else's personal data. Admins only; never logged.
public class MentorReference
{
    public const int MaxNameLength = 100;
    public const int MaxEmailLength = 254;
    public const int MaxPhoneLength = 30;
    public const int MaxRelationshipLength = 200;

    public Guid Id { get; set; }
    public Guid ApplicationId { get; set; }
    public string Name { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Relationship { get; set; }
}

// Every status change (and the submission itself, with no FromStatus and no ChangedById).
public class MentorApplicationEvent
{
    public const int MaxNoteLength = 2000;

    public Guid Id { get; set; }
    public Guid ApplicationId { get; set; }
    public MentorApplicationStatus? FromStatus { get; set; }
    public MentorApplicationStatus ToStatus { get; set; }
    // The Admin who made the change; null for the applicant's submission or once that Admin is deleted.
    public Guid? ChangedById { get; set; }
    // Internal reviewer note: Admins only, never shown to the applicant, never logged.
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
