namespace Api.Data.Entities;

// Sprint 6 (SPEC.md): live sessions, registration with a waitlist, in-session chat and sent reminders.

// Stored statuses only: "Ended" is computed from the start and length, never stored.
public enum LiveSessionStatus { Scheduled, Cancelled }

// A live session hosted by a Mentor or Creator in one community. Table `sessions` (the class isn't
// called Session, to keep clear of ASP.NET's own sessions).
public class LiveSession
{
    public const int MaxTitleLength = 80;
    public const int MaxDescriptionLength = 1000;
    public const int MinDurationMinutes = 15;
    public const int MaxDurationMinutes = 180;
    public const int MinCapacity = 2;
    public const int MaxCapacity = 100;
    public const int MaxRoomIdLength = 100;

    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public Guid HostId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public bool FlaggedByScreening { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public int DurationMinutes { get; set; }
    // Attendees, not counting the host.
    public int Capacity { get; set; }
    public LiveSessionStatus Status { get; set; }
    // The session's Azure Communication Services room (set when the room is made). An id, not a secret.
    public string? AcsRoomId { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset EndsAt => StartsAt.AddMinutes(DurationMinutes);
}

// Left: the person left (they can register again). Removed: the host removed them (they can't).
public enum RegistrationStatus { Registered, Waitlisted, Left, Removed }

// One row per person per session (the key). The waitlist is the Waitlisted rows in RequestedAt order.
public class SessionRegistration
{
    public const int MaxAcsUserIdLength = 200;

    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }
    public RegistrationStatus Status { get; set; }
    // When they last asked for a place: their waitlist order.
    public DateTimeOffset RequestedAt { get; set; }
    // When they got a place (straight away or by promotion). Set while Registered.
    public DateTimeOffset? RegisteredAt { get; set; }
    // Listen-only in the room until unmuted; can't chat.
    public bool Muted { get; set; }
    // Their Azure Communication Services identity, made on first join. An id, not a secret.
    public string? AcsUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

// A screened chat message. The text is never logged; kept 30 days after the session unless reported.
public class SessionChatMessage
{
    public const int MaxTextLength = 500;

    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public Guid AuthorId { get; set; }
    public string Text { get; set; } = "";
    public bool FlaggedByScreening { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid? DeletedById { get; set; }
}

public enum SessionReminderKind { Before24Hours, Before15Minutes }

// A reminder that went out. The key includes the start time, so a moved session reminds again.
public class SessionReminderSent
{
    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }
    public SessionReminderKind Kind { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset SentAt { get; set; }
}
