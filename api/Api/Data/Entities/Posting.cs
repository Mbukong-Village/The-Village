namespace Api.Data.Entities;

// Sprint 4: posts, comments and likes in a community, plus the house rules, blocks and reports they
// depend on. Text is plain text only: it is stored as typed (trimmed) and never as HTML.

// Published: everyone allowed to read sees it. Pending: waiting for a Moderator (screening flagged it,
// or Posting:ReviewAllPosts holds every new or edited post), so only its author sees it. Rejected: a
// Moderator turned it down; only its author sees it, marked "Not approved". Blocked text is never
// saved, so it has no status.
public enum ContentStatus { Published, Pending, Rejected }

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
    // Review (posts only): when it last went into the queue (creation or an edit), whether screening
    // flagged its current text, and the Moderator's decision. Approving checks SubmittedAt, so a post
    // edited while a Moderator reads it isn't approved unseen.
    public const int MaxRejectionReasonLength = 500;
    public DateTimeOffset? SubmittedAt { get; set; }
    public bool FlaggedByScreening { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public Guid? ReviewedById { get; set; }
    public string? RejectionReason { get; set; }
    // Kept in step with post_likes and post_comments by single UPDATE statements, so two requests at
    // once can't lose a count.
    public int LikeCount { get; set; }
    public int CommentCount { get; set; }
    // Pictures attached when it was written (content_images); set once. A post with pictures may have no text.
    public int ImageCount { get; set; }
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
    // Kept by EngagementService in the same statement that adds or removes a like.
    public int LikeCount { get; set; }
    // A picture attached when it was written (at most 1); a comment with one may have no text.
    public int ImageCount { get; set; }
    // Review, as for posts: comments with a picture, or that screening flags, wait for a Moderator.
    public DateTimeOffset? SubmittedAt { get; set; }
    public bool FlaggedByScreening { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public Guid? ReviewedById { get; set; }
    public string? RejectionReason { get; set; }
}

/*
 * A picture in a post or comment (SPEC.md "Pictures in posts and comments"). Its id is the stored
 * picture's id (ImageService keys). Uploaded first, unattached; attached to one post or comment when
 * that is written, with the writer's declaration that any child shown is their own or they have
 * permission (DeclaredAt). RemovedAt: the stored copies are gone (deleted with its post or comment,
 * or never attached); the row stays until its post or comment is purged.
 */
public class ContentImage
{
    public const int MaxPerPost = 4;
    public const int MaxPerComment = 1;

    public Guid Id { get; set; }
    public Guid UploaderId { get; set; }
    public Guid? PostId { get; set; }
    public Guid? CommentId { get; set; }
    public int Position { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int ThumbnailWidth { get; set; }
    public int ThumbnailHeight { get; set; }
    public long Bytes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? AttachedAt { get; set; }
    public DateTimeOffset? DeclaredAt { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
}

// One row per person and comment (primary key), as for posts.
public class CommentLike
{
    public Guid CommentId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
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

public enum ReportTarget { Post, Comment, Video, Session, SessionParticipant, SessionChatMessage }

public enum ReportStatus { Open, Actioned, Dismissed }

// A report on a post, comment or video. One per person per item. Moderators act on it (Actioned, e.g. the
// video was removed) or dismiss it; ResolvedAt and ResolvedById say who and when.
public class ContentReport
{
    public Guid Id { get; set; }
    public ReportTarget TargetType { get; set; }
    public Guid TargetId { get; set; }
    // Null once the reporter deletes their account: the report stays.
    public Guid? ReporterId { get; set; }
    public string Reason { get; set; } = "";
    public const int MaxNoteLength = 500;
    // The reporter's optional note. Never logged.
    public string? Note { get; set; }
    public ReportStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ResolvedById { get; set; }
}
