namespace Api.Data.Entities;

public enum CommunityKind { Monthly, Topic }

public enum MembershipSource { Auto, Joined }

// A community. Monthly ones are age-based and maintained by the system (CommunitySync, from
// Cohorts:HighestMonth); Topic ones are created by Admins.
public class Community
{
    public Guid Id { get; set; }

    // Stable key for Monthly communities: "expecting", "month-7" or "range-3-5y". Null for Topic.
    public string? Key { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public CommunityKind Kind { get; set; }

    // Monthly: the month for "Month N", or the first month of a range community; null for Expecting and Topic.
    public int? MonthNumber { get; set; }
    public int SortOrder { get; set; }

    // False for Monthly communities the current Cohorts:HighestMonth setting doesn't use.
    public bool IsActive { get; set; } = true;
    // Archived communities stay visible so members can rejoin. ArchivedAt is the one source of truth;
    // IsArchived is worked out from it (not stored), so the two can never disagree.
    public DateTimeOffset? ArchivedAt { get; set; }
    public bool IsArchived => ArchivedAt is not null;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public List<CommunityAgeRange> AgeRanges { get; set; } = [];
}

// Tags a community with an age range it suits (one row per pair), e.g. "Potty Training" with 12-35m
// and 3-5y. AgeRangeCode is a key from AgeCalculationEngine.AgeRanges; a check constraint enforces it.
public class CommunityAgeRange
{
    public Guid CommunityId { get; set; }
    public string AgeRangeCode { get; set; } = "";
}

// One row per parent and community (unique). A membership is current while LeftAt is null.
// OptedOut means the parent left a Monthly community themselves, so it is never re-added automatically.
public class CommunityMembership
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid CommunityId { get; set; }
    public DateTimeOffset JoinedAt { get; set; }
    public DateTimeOffset? LeftAt { get; set; }
    public bool OptedOut { get; set; }
    public MembershipSource Source { get; set; }

    public Community Community { get; set; } = null!;
}

public enum MembershipEventType { Joined, Left }

// How a membership changed: by the member, by the daily job (a child's age), or by an Admin archiving.
public enum MembershipEventCause { Manual, Automatic, Archive }

// One row for every join and leave, of any community, for the feed and analytics. Append-only.
public class CommunityMembershipEvent
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid CommunityId { get; set; }
    public MembershipEventType Type { get; set; }
    public MembershipEventCause Cause { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

// A change to a parent's Monthly communities: a move (from and to), a join (no from) or a leave (no to).
public class CohortMoveEvent
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? FromCommunityId { get; set; }
    public Guid? ToCommunityId { get; set; }
    public DateOnly MovedOn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public Community? From { get; set; }
    public Community? To { get; set; }
}

// When a scheduled job last finished, so a restart can catch up on a missed run.
public class ScheduledJobRun
{
    public string JobName { get; set; } = "";
    public DateTimeOffset LastCompletedAt { get; set; }
}
