namespace Api.Data.Entities;

// Sprint 4: posts, comments and likes in a community, plus the house rules, blocks and reports they
// depend on. Text is plain text only: it is stored as typed (trimmed) and never as HTML.

// Published: everyone allowed to read sees it. Pending: screening flagged it, so only its author sees
// it until a Moderator decides. Blocked text is never saved, so it has no status.
public enum ContentStatus { Published, Pending }

public class Post
{
    public const int MaxBodyLength = 2000;

    public Guid Id { get; set; }
    public Guid CommunityId { get; set; }
    public Guid AuthorId { get; set; }
    public string Body { get; set; } = "";
    public ContentStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    // Set on every edit: the "Edited" label.
    public DateTimeOffset? EditedAt { get; set; }
    // Hidden at once when set; the daily purge removes the row 30 days later unless it has an open report.
    public DateTimeOffset? DeletedAt { get; set; }
    // A locked post takes no new comments.
    public DateTimeOffset? LockedAt { get; set; }
    // Kept in step with post_likes and post_comments by single UPDATE statements, so two requests at
    // once can't lose a count.
    public int LikeCount { get; set; }
    public int CommentCount { get; set; }
}

public class PostComment
{
    public const int MaxBodyLength = 1000;

    public Guid Id { get; set; }
    public Guid PostId { get; set; }
    public Guid AuthorId { get; set; }
    public string Body { get; set; } = "";
    public ContentStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EditedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}

// One row per person and post (primary key), so liking twice can't add a second row.
public class PostLike
{
    public Guid PostId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// A version of the house rules; the highest version is the current one. Publishing a new version
// means everyone accepts again before they next post or comment.
public class HouseRulesVersion
{
    public int Version { get; set; }
    public string Text { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
}

public class HouseRulesAcceptance
{
    public Guid UserId { get; set; }
    public int Version { get; set; }
    public DateTimeOffset AcceptedAt { get; set; }
}

// Blocker no longer sees Blocked's content, and Blocked no longer sees Blocker's (both directions).
public class UserBlock
{
    public Guid BlockerId { get; set; }
    public Guid BlockedId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public enum ReportTarget { Post, Comment }

public enum ReportStatus { Open, Actioned, Dismissed }

// A report on a post or comment. Sprint 4 only needs "is there an open report?" (the purge keeps
// reported content); the reporting screens and moderator console come later.
public class ContentReport
{
    public Guid Id { get; set; }
    public ReportTarget TargetType { get; set; }
    public Guid TargetId { get; set; }
    // Null once the reporter deletes their account: the report stays.
    public Guid? ReporterId { get; set; }
    public string Reason { get; set; } = "";
    public ReportStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
