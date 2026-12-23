namespace Api.Data.Entities;

// Sprint 5: a video uploaded straight to the video provider (Bunny Stream) for one community. The file
// never passes through the API; this row tracks it. See SPEC.md Sprint 5, "Statuses", for the moves
// between statuses (VideoRules applies them). Draft: created, the file not yet received. Removed: taken
// down by a Moderator after publishing (an Admin can restore it); see VideoRemoval.
public enum VideoStatus { Draft, Uploaded, Processing, PendingReview, Published, Rejected, Failed, Removed }

// Why a reviewer rejected or removed a video. Other needs a note.
public enum VideoRejectReason { Unsafe, Privacy, ChildIdentifiable, PoorQuality, OffTopic, Rights, Other }

public enum VideoReviewDecision { Approved, Rejected }

// Why a video failed. Never the provider's own error text.
public enum VideoFailure { VideoTooLong, VideoTooLarge, NotAVideo, ProcessingFailed, UploadExpired, ProcessingTimedOut }

public class Video
{
    public const int MaxTitleLength = 80;
    public const int MaxDescriptionLength = 500;
    public const int MaxRejectionReasonLength = 500;
    public const int MaxProviderIdLength = 64;
    public const int MaxThumbnailFileNameLength = 100;

    public Guid Id { get; set; }
    public Guid UploaderId { get; set; }
    // The one community it belongs to, chosen at upload from those the uploader has joined.
    public Guid CommunityId { get; set; }
    // The provider's id for the video (unique). Never a secret, token or file path.
    public string ProviderVideoId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public VideoStatus Status { get; set; }

    // The file: what the browser said it would send, then what the provider reports after processing.
    public string ContentType { get; set; } = "";
    public long DeclaredSizeBytes { get; set; }
    public long? SizeBytes { get; set; }
    public double? DurationSeconds { get; set; }
    // The thumbnail's file name on the provider (e.g. "thumbnail.jpg"), not an address: addresses are
    // signed each time they're shown, because signed ones expire.
    public string? ThumbnailFileName { get; set; }
    public VideoFailure? FailureCode { get; set; }

    public DateTimeOffset UploadExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UploadedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    // Hidden at once when set; removed from the provider and then from the table later.
    public DateTimeOffset? DeletedAt { get; set; }
    // When the provider's copy was removed (after a refusal, a failure or the uploader deleting it). Null
    // while a copy that should go is still there, so the daily job retries.
    public DateTimeOffset? ProviderDeletedAt { get; set; }

    // Review, as for posts: SubmittedAt is when it entered the queue; a decision must name it.
    public DateTimeOffset? SubmittedAt { get; set; }
    public bool FlaggedByScreening { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public Guid? ReviewedById { get; set; }
    // The reviewer's note to the uploader (required for Other), shown with the reason code.
    public string? RejectionReason { get; set; }
    public VideoRejectReason? RejectionCode { get; set; }

    // Set when approved; cleared never (a removed and restored video keeps its first publish date).
    public DateTimeOffset? PublishedAt { get; set; }
    // Suitable for children (Kids Zone, Sprint 10). Only an Admin sets it.
    public bool IsKidSafe { get; set; }
    // Set when the uploader edits the title or description ("Edited").
    public DateTimeOffset? EditedAt { get; set; }
    // Kept in the same statement that adds or removes a like, comment or view (as posts keep theirs).
    public int LikeCount { get; set; }
    public int CommentCount { get; set; }
    public int ViewCount { get; set; }
}

// One review decision (SPEC.md Sprint 5, "Every video is reviewed"). A video can have several if it's
// reviewed again later. ReviewerId is null once the reviewer's account is deleted.
public class VideoReview
{
    public const int MaxNoteLength = 500;

    public Guid Id { get; set; }
    public Guid VideoId { get; set; }
    public Guid? ReviewerId { get; set; }
    public VideoReviewDecision Decision { get; set; }
    // Required when rejected; null when approved.
    public VideoRejectReason? Reason { get; set; }
    public string? Note { get; set; }
    // What the reviewer set when approving (Admins only).
    public bool KidSafe { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// The evidence kept when a Moderator removes a published video: who, why, when, and a copy of what was
// shown at the time. An Admin can restore the video; the row stays, with who restored it and when. It
// lives as long as the video row (what account deletion does to it is an open question in SPEC.md).
public class VideoRemoval
{
    public const int MaxNoteLength = 500;

    public Guid Id { get; set; }
    public Guid VideoId { get; set; }
    public Guid? RemovedById { get; set; }
    public VideoRejectReason Reason { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset RemovedAt { get; set; }
    // Copies, taken when removed.
    public Guid UploaderId { get; set; }
    public Guid CommunityId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateTimeOffset? RestoredAt { get; set; }
    public Guid? RestoredById { get; set; }
}

// The uploader's rights declaration for one video (SPEC.md Sprint 5, "The declaration"): which wording
// they accepted and when. One per video; the wording itself lives in the spec and the web app.
public class RightsDeclaration
{
    // Bump when the wording changes, so each row says what was agreed to.
    public const int CurrentVersion = 1;

    public Guid VideoId { get; set; }
    public Guid UserId { get; set; }
    public int DeclarationVersion { get; set; }
    public DateTimeOffset AcceptedAt { get; set; }
}

// One view per person per video (the key), so recording it twice counts once.
public class VideoViewRecord
{
    public Guid VideoId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset ViewedAt { get; set; }
}

// A comment on a video: the same shape and rules as a post comment (SPEC.md Sprint 4), with VideoId.
public class VideoComment
{
    public const int MaxBodyLength = PostComment.MaxBodyLength;

    public Guid Id { get; set; }
    public Guid VideoId { get; set; }
    public Guid AuthorId { get; set; }
    public string Body { get; set; } = "";
    public ContentStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EditedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public int LikeCount { get; set; }
}

// One like per person per video, and per person per video comment (the keys).
public class VideoLike
{
    public Guid VideoId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class VideoCommentLike
{
    public Guid CommentId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

// "Not interested": the video never comes back in this person's feed. Nobody else is affected.
public class VideoNotInterested
{
    public Guid VideoId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
