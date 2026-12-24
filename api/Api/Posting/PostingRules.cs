using System.Text;
using System.Text.RegularExpressions;
using Api.Data.Entities;

namespace Api.Posting;

// Why a posting request was refused. Endpoints map each to a status and a machine code (Code below).
public enum PostingError
{
    CommunityNotFound, PostNotFound, CommentNotFound, NotAMember, CommunityArchived,
    AccountSuspended, EmailUnverified, HouseRulesNotAccepted, HouseRulesOutdated,
    NotAuthor, NotModerator, BodyEmpty, BodyTooLong, ContentBlocked, PersonalDetailsWarning,
    PostLocked, PostAwaitingReview, CannotBlockSelf, RateLimited,
    PostRejected, NotAwaitingReview, ChangedDuringReview, CannotReviewOwn, ReasonTooLong, CannotBlockTeam, CannotBlockFormerMember,
    TooManyImages, ImagesNotDeclared, ImageNotAvailable, CannotReportOwn, ReportReasonInvalid, NoteTooLong,
}

// What screening means for a save: publish, hold for a Moderator, refuse, or ask the author to
// confirm the personal details first.
public enum ScreenAction { Publish, HoldForReview, Refuse, AskToConfirm }

public record ScreenDecision(ScreenAction Action, IReadOnlyList<PersonalDetail> Details);

// Facts about a would-be writer in one community.
public record WriterFacts(
    bool IsMember, bool CommunityReadOnly, bool IsSuspended, bool EmailVerified, bool AcceptedCurrentHouseRules);

public record CleanedText(string? Text, PostingError? Error);

// The posting rules as pure functions (SPEC.md Sprint 4), unit-tested in PostingRulesTests. PostService
// loads the facts and applies the answers.
public static partial class PostingRules
{
    // Reading needs the community to be visible to this person and a current membership. A
    // non-member of an archived community gets "not found", as everywhere else for archived ones.
    public static PostingError? CanRead(bool communityVisible, bool isMember, bool communityReadOnly) =>
        !communityVisible ? PostingError.CommunityNotFound
        : isMember ? null
        : communityReadOnly ? PostingError.CommunityNotFound
        : PostingError.NotAMember;

    // Posting, commenting and editing: an active member of a community that isn't archived, not
    // suspended, with a verified email, who has accepted the current house rules. Checked in this order.
    public static PostingError? CanWrite(WriterFacts f) =>
        !f.IsMember ? PostingError.NotAMember
        : f.CommunityReadOnly ? PostingError.CommunityArchived
        : f.IsSuspended ? PostingError.AccountSuspended
        : !f.EmailVerified ? PostingError.EmailUnverified
        : !f.AcceptedCurrentHouseRules ? PostingError.HouseRulesNotAccepted
        : null;

    // Others see only published, undeleted content from people neither blocking nor blocked by them.
    // Authors also see their own Pending content ("awaiting review").
    public static bool CanSee(Guid readerId, Guid authorId, ContentStatus status, bool deleted, bool authorHidden) =>
        !deleted && !authorHidden && (status == ContentStatus.Published || authorId == readerId);

    public static PostingError? CanComment(bool locked, ContentStatus postStatus) =>
        locked ? PostingError.PostLocked : NotPublished(postStatus);

    // Likes: a post awaiting review or rejected can't be liked (only its author can see it). Locked posts can.
    public static PostingError? CanLike(ContentStatus postStatus) => NotPublished(postStatus);

    private static PostingError? NotPublished(ContentStatus status) => status switch
    {
        ContentStatus.Pending => PostingError.PostAwaitingReview,
        ContentStatus.Rejected => PostingError.PostRejected,
        _ => null,
    };

    // Approving or rejecting a post: Moderators and Admins only, never their own post, only while it
    // waits for review, and only the version they saw (its SubmittedAt), so an edit made meanwhile
    // goes back to the queue instead of being decided unseen.
    public static PostingError? CanReview(
        bool isModerator, Guid reviewerId, Guid authorId, ContentStatus status, bool deleted,
        DateTimeOffset? submittedAt, DateTimeOffset seenSubmittedAt) =>
        !isModerator ? PostingError.NotModerator
        : deleted ? PostingError.PostNotFound
        : reviewerId == authorId ? PostingError.CannotReviewOwn
        : status != ContentStatus.Pending ? PostingError.NotAwaitingReview
        : submittedAt != seenSubmittedAt ? PostingError.ChangedDuringReview
        : null;

    // A rejection reason is optional, plain text, up to 500 characters; blank means none.
    public static CleanedText CleanReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return new CleanedText(null, null);
        var cleaned = Clean(reason, Post.MaxRejectionReasonLength);
        return cleaned.Error == PostingError.BodyTooLong ? new CleanedText(null, PostingError.ReasonTooLong) : cleaned;
    }

    // Pictures (SPEC.md "Pictures in posts and comments"): at most `max` (4 on a post, 1 on a comment), and
    // only with the writer's declaration that any child shown is their own or they have permission.
    public static PostingError? CheckImages(int count, int max, bool declared) =>
        count > max ? PostingError.TooManyImages
        : count > 0 && !declared ? PostingError.ImagesNotDeclared
        : null;

    // Text is optional when there are pictures; otherwise as Clean.
    public static CleanedText CleanBody(string? raw, int max, bool hasImages)
    {
        var cleaned = Clean(raw, max);
        return cleaned.Error == PostingError.BodyEmpty && hasImages ? new CleanedText("", null) : cleaned;
    }

    // Report reasons, as for videos.
    public static PostingError? CheckReport(string? reason, string? note) =>
        reason is null || !Api.Videos.VideoRules.ReportReasons.Contains(reason.Trim().ToLowerInvariant()) ? PostingError.ReportReasonInvalid
        : note is not null && note.Trim().Length > ContentReport.MaxNoteLength ? PostingError.NoteTooLong
        : null;

    public static PostingError? CanChange(Guid userId, Guid authorId) => userId == authorId ? null : PostingError.NotAuthor;

    // Blocked is refused even if confirmed; personal details need confirming before anything else;
    // then Flagged waits for review.
    public static ScreenDecision Decide(ScreeningResult result, bool confirmed) =>
        result.Verdict == ScreeningVerdict.Blocked ? new(ScreenAction.Refuse, [])
        : result.PersonalDetails.Count > 0 && !confirmed ? new(ScreenAction.AskToConfirm, result.PersonalDetails)
        : result.Verdict == ScreeningVerdict.Flagged ? new(ScreenAction.HoldForReview, [])
        : new(ScreenAction.Publish, []);

    // What a save leads to. Pending when screening flags it, when every post is reviewed (reviewAll:
    // new posts and edits alike, so an approved post can't be changed unseen), or when a rejected
    // item is edited (it goes back for review). Otherwise a new item is Published and an edit keeps
    // its status, so editing can't take an item out of review. Comments pass reviewAll only when they
    // have a picture; new posts with pictures pass it too (every picture is reviewed).
    public static ContentStatus StatusFor(ScreenAction action, ContentStatus? current = null, bool reviewAll = false) =>
        action == ScreenAction.HoldForReview || reviewAll || current == ContentStatus.Rejected
            ? ContentStatus.Pending
            : current ?? ContentStatus.Published;

    // Plain text only: line endings become \n, HTML tags and comments are removed (never stored or
    // returned), control characters other than newline and tab are dropped, and the result is
    // trimmed. Length counts characters as Postgres does (code points), from 1 to max.
    public static CleanedText Clean(string? raw, int max)
    {
        var text = (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        text = HtmlComment().Replace(text, "");
        text = HtmlTag().Replace(text, "");
        var kept = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
            if (!Rune.IsControl(rune) || rune.Value is '\n' or '\t') kept.Append(rune.ToString());
        text = kept.ToString().Trim();

        var length = text.EnumerateRunes().Count();
        return length == 0 ? new(null, PostingError.BodyEmpty)
            : length > max ? new(null, PostingError.BodyTooLong)
            : new(text, null);
    }

    // The machine code an endpoint returns as the problem's title: the name itself ("NotAMember",
    // "PersonalDetailsWarning", "PostNotFound", ...), one style for every posting error.
    public static string Code(PostingError e) =>
        Enum.IsDefined(e) ? e.ToString() : throw new ArgumentOutOfRangeException(nameof(e), e, null);

    // A tag starts with a letter, "/" or "!" right after "<", so "3 < 5" and "<3" stay as typed.
    [GeneratedRegex(@"</?[A-Za-z!][^<>]*>", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex HtmlComment();
}
