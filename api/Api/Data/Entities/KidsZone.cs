namespace Api.Data.Entities;

// A parent's Kids Zone PIN (SPEC.md Sprint 10, "Kids Zone"): one per account, stored only as a salted
// hash (IPasswordHasher). The PIN itself is never stored, logged, audited or sent back.
public class KidsZonePin
{
    public const int MaxHashLength = 200;

    public Guid UserId { get; set; }
    public string PinHash { get; set; } = "";
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

// One video a child watched in Kids Zone: when it started and how many seconds played. Only the child's
// parent sees it; it's never logged. The video goes to null if its row is deleted, so the entry can still
// show as "No longer available". Removed after 90 days.
public class KidsWatchEntry
{
    public Guid Id { get; set; }
    public Guid ChildId { get; set; }
    public Guid? VideoId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public int Seconds { get; set; }
}

// A child's Kids Zone settings, set by the parent: play the next video by itself (off by default) and an
// optional daily watching time, counted in the parent's time zone. ExtraMinutesToday holds the 15-minute
// extensions given with the PIN on ExtraMinutesDate (the parent's local date).
public class KidsChildSettings
{
    public const int MinDailyMinutes = 15;
    public const int MaxDailyMinutes = 240;
    public const int MaxTimeZoneLength = 64;

    public Guid ChildId { get; set; }
    public bool PlayNext { get; set; }
    public int? DailyMinutes { get; set; }
    public string TimeZone { get; set; } = "UTC";
    public int ExtraMinutesToday { get; set; }
    public DateOnly? ExtraMinutesDate { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
