using Api.Data.Entities;

namespace Api.Videos;

// Why a video request was refused. Endpoints map each to a status and a machine code.
public enum VideoError
{
    TitleEmpty, TitleTooLong, DescriptionTooLong, VideoTypeNotAllowed, VideoEmpty, VideoTooLarge, RightsNotConfirmed,
    ReasonTooLong, NotACreator, NotModerator, CannotReviewOwn, VideoNotFound, NotAwaitingReview, ChangedDuringReview,
    UploadNotReceived, AccountSuspended, EmailUnverified, HouseRulesNotAccepted, ContentBlocked, PersonalDetailsWarning,
    RateLimited, VideoServiceUnavailable, VideoNotReady, CommunityNotFound, NotAMember,
    KidSafeAdminOnly, NotAdmin, ReasonRequired, ReasonInvalid, NoteRequired, NoteTooLong, NotPublished, NotRemoved,
    CannotReportOwn, ReportNotFound, ReportTypeNotSupported,
    // Comments and likes (the Sprint 4 rules, shared with posts).
    CommentNotFound, NotAuthor, BodyEmpty, BodyTooLong,
    // Creators and editing.
    ProfileNotFound, VideoRemoved, BioTooLong,
    // The feed.
    CursorInvalid, CannotBlockSelf,
}

// Something that can move a video to another status.
public enum VideoEvent { UploadConfirmed, ProcessingStarted, Ready, Failed, UploadExpired, TimedOut, Approved, Rejected }

public record ProcessedOutcome(VideoStatus Status, VideoFailure? Failure);

// The video rules as pure functions (SPEC.md Sprint 5), unit-tested in VideoRulesTests.
public static class VideoRules
{
    // The allowed file types: the file name's extension must match the declared type.
    public static readonly IReadOnlyDictionary<string, string> AllowedTypes = new Dictionary<string, string>
    {
        [".mp4"] = "video/mp4",
        [".mov"] = "video/quicktime",
        [".webm"] = "video/webm",
    };

    public static VideoError? CheckFile(string? fileName, string? contentType, long sizeBytes, long maxSizeBytes)
    {
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        var type = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
        if (!AllowedTypes.TryGetValue(ext, out var expected) || expected != type) return VideoError.VideoTypeNotAllowed;
        if (sizeBytes <= 0) return VideoError.VideoEmpty;
        return sizeBytes > maxSizeBytes ? VideoError.VideoTooLarge : null;
    }

    // The status a video moves to, or null when the event changes nothing from here. Repeated and
    // late events land on a status that no longer accepts them, which is what makes repeats harmless.
    public static VideoStatus? Next(VideoStatus current, VideoEvent e) => (current, e) switch
    {
        (VideoStatus.Draft, VideoEvent.UploadConfirmed) => VideoStatus.Uploaded,
        (VideoStatus.Draft or VideoStatus.Uploaded, VideoEvent.ProcessingStarted) => VideoStatus.Processing,
        (VideoStatus.Draft or VideoStatus.Uploaded or VideoStatus.Processing, VideoEvent.Ready) => VideoStatus.PendingReview,
        // Refused when the provider is done with it (too long, too large, or it couldn't be encoded):
        // Rejected with the reason in failure_code, no reviewer needed.
        (VideoStatus.Draft or VideoStatus.Uploaded or VideoStatus.Processing, VideoEvent.Failed) => VideoStatus.Rejected,
        (VideoStatus.Draft, VideoEvent.UploadExpired) => VideoStatus.Failed,
        (VideoStatus.Uploaded or VideoStatus.Processing, VideoEvent.TimedOut) => VideoStatus.Failed,
        (VideoStatus.PendingReview, VideoEvent.Approved) => VideoStatus.Published,
        (VideoStatus.PendingReview, VideoEvent.Rejected) => VideoStatus.Rejected,
        _ => null,
    };

    // The provider has finished with a video (Ready or Failed): ready goes to review unless the provider
    // reports a file over our limits (Bunny has no per-upload limits, so this is where they're enforced);
    // failed keeps the failure, or ProcessingFailed when the provider gave no reason we know. Null:
    // nothing changes (the provider isn't finished, or the video has moved on).
    public static ProcessedOutcome? OnProcessed(VideoStatus current, ProviderVideo r, long maxSizeBytes, int maxDurationSeconds)
    {
        if (r.State is not (ProviderState.Ready or ProviderState.Failed)) return null;
        var failure = r.State == ProviderState.Failed ? r.Failure ?? VideoFailure.ProcessingFailed
            : r.SizeBytes > maxSizeBytes ? VideoFailure.VideoTooLarge
            : r.DurationSeconds > maxDurationSeconds ? VideoFailure.VideoTooLong
            : (VideoFailure?)null;
        var next = Next(current, failure is null ? VideoEvent.Ready : VideoEvent.Failed);
        return next is null ? null : new ProcessedOutcome(next.Value, failure);
    }

    // Stuck: an upload never finished (its link has expired and it started over StuckAfter ago), or the
    // provider has been working on it for over StuckAfter since it arrived. Returns the event to apply,
    // or null if it isn't stuck.
    public static readonly TimeSpan StuckAfter = TimeSpan.FromHours(2);

    public static VideoEvent? Stuck(VideoStatus status, DateTimeOffset createdAt, DateTimeOffset? uploadedAt, DateTimeOffset uploadExpiresAt, DateTimeOffset now) =>
        status switch
        {
            VideoStatus.Draft when now - createdAt > StuckAfter && now > uploadExpiresAt => VideoEvent.UploadExpired,
            VideoStatus.Uploaded or VideoStatus.Processing when now - (uploadedAt ?? createdAt) > StuckAfter => VideoEvent.TimedOut,
            _ => null,
        };

    // Who can see a video (SPEC.md Sprint 5): the uploader always; reviewers (Moderators and Admins)
    // anything that has reached review (waiting, published, rejected or removed); everyone else only a
    // published video, and never across a block. Anything else looks like no video at all (null: can see).
    public static VideoError? CanSee(VideoStatus status, bool isMine, bool isReviewer, bool blocked)
    {
        if (isMine) return null;
        if (isReviewer && IsReviewable(status)) return null;
        if (blocked) return VideoError.VideoNotFound;
        return status == VideoStatus.Published ? null : VideoError.VideoNotFound;
    }

    // Who can watch: as CanSee, but there must be something to play. The uploader asking too early is told
    // it isn't ready; a failed video has nothing to play.
    public static VideoError? CanWatch(VideoStatus status, bool isMine, bool isReviewer, bool blocked)
    {
        if (isMine)
            return status switch
            {
                VideoStatus.Draft or VideoStatus.Uploaded or VideoStatus.Processing => VideoError.VideoNotReady,
                VideoStatus.Failed => VideoError.VideoNotFound,
                _ => null,
            };
        return CanSee(status, isMine, isReviewer, blocked);
    }

    // Who can upload videos and write a creator bio (SPEC.md Sprint 5; decided December 2026): every
    // community role, Parents included. Every video still waits for a Moderator or Admin before anyone
    // else sees it. A Mentor or Specialist still waiting for approval has none of these roles.
    public static readonly string[] UploaderRoles = [Role.Parent, Role.Mentor, Role.Specialist, Role.Moderator, Role.Admin];

    public static bool CanUpload(IEnumerable<string> roles) => roles.Any(r => UploaderRoles.Contains(r));

    // After CanSee/CanWatch, the community (SPEC.md Sprint 5, "Who can see a video", step 3): the uploader and
    // reviewers are let through; anyone else must be a member. A community hidden from the reader (unknown,
    // or Monthly for a non-parent), or archived or no longer in use when they aren't in it: VideoNotFound.
    // Otherwise a non-member gets NotAMember, and only the community is named so they can join.
    public static VideoError? CanReach(bool isMine, bool isReviewer, bool communityVisible, bool isMember, bool communityClosed) =>
        isMine || isReviewer ? null
            : !communityVisible ? VideoError.VideoNotFound
            : isMember ? null
            : communityClosed ? VideoError.VideoNotFound
            : VideoError.NotAMember;

    // Statuses a reviewer can see and watch.
    public static bool IsReviewable(VideoStatus status) =>
        status is VideoStatus.PendingReview or VideoStatus.Published or VideoStatus.Rejected or VideoStatus.Removed;

    // A reviewer's reason for rejecting or removing: a code from the list, and a note (required for Other).
    // Returns the cleaned note.
    public static (VideoRejectReason? Reason, string? Note, VideoError? Error) CheckReason(string? reason, string? note)
    {
        if (string.IsNullOrWhiteSpace(reason)) return (null, null, VideoError.ReasonRequired);
        if (!Enum.TryParse<VideoRejectReason>(reason.Replace("_", "").Replace("-", "").Replace(" ", ""), ignoreCase: true, out var code)
            || !Enum.IsDefined(code) || int.TryParse(reason, out _))
            return (null, null, VideoError.ReasonInvalid);
        var cleaned = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (cleaned is { Length: > VideoReview.MaxNoteLength }) return (null, null, VideoError.NoteTooLong);
        if (code == VideoRejectReason.Other && cleaned is null) return (null, null, VideoError.NoteRequired);
        return (code, cleaned, null);
    }

    // The reasons a member can give when reporting, the same as for posts.
    public static readonly IReadOnlySet<string> ReportReasons = new HashSet<string> { "harmful", "child_safety", "harassment", "spam", "personal_info", "other" };
    // A report that a video puts a child at risk: while one is open the video is kept out of feeds.
    public const string ChildSafetyReason = "child_safety";

    // The admins are told when the oldest waiting video has waited more than StaleAfter, at most once per
    // StaleAfter, so a stuck queue doesn't flood them.
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    public static bool ShouldAlertStale(DateTimeOffset? oldestWaitingSince, DateTimeOffset? lastAlertAt, DateTimeOffset now) =>
        oldestWaitingSince is { } oldest && now - oldest > StaleAfter && (lastAlertAt is not { } last || now - last >= StaleAfter);
}
