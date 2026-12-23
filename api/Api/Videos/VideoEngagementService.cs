using Api.Auth;
using Api.Data;
using Api.Data.Entities;
using Api.Posting;
using Api.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Videos;

public record VideoCommentView(
    Guid Id, Guid VideoId, PublicProfile Author, string Body, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt,
    bool IsMine, bool IsPending, int LikeCount, bool IsLiked);

public record VideoLikeView(Guid VideoId, int LikeCount, bool IsLiked);

public record VideoCommentLikeView(Guid CommentId, int LikeCount, bool IsLiked);

public record VideoViewCount(int ViewCount);

/*
 * Views, comments and likes on videos (SPEC.md Sprint 5, "Viewing, editing and deleting; views, comments
 * and likes"). Who may see a video is PublishingService.AccessAsync, the same check as reading it, so a
 * non-member gets NotAMember naming only the community. Writing follows the Sprint 4 rules through
 * PostService's own pieces: the writer checks (suspended, unverified, house rules), the same screening,
 * and one comment limit shared with posts. Likes use EngagementService's one-statement count changes.
 * Comment text is never logged.
 */
public class VideoEngagementService(
    AppDbContext db, PostService posts, PublishingService publishing, EngagementService engagement,
    IOptions<RateLimitSettings> limits, TimeProvider time)
{
    public const int CommentsPageSize = PostService.CommentsPageSize;

    // ---- Views ----

    // One view per person per video (the key), counted only for someone else's published video.
    public async Task<VideoResult<VideoViewCount>> RecordViewAsync(Guid userId, Guid videoId, CancellationToken ct = default)
    {
        var (video, refused) = await ReadableAsync(userId, videoId, ct);
        if (video is null) return Refused<VideoViewCount>(refused!.Value);
        if (video.Status == VideoStatus.Published && video.UploaderId != userId)
        {
            var now = posts.Now();
            await db.Database.ExecuteSqlAsync($"""
                WITH added AS (INSERT INTO video_views (video_id, user_id, viewed_at) VALUES ({videoId}, {userId}, {now}) ON CONFLICT DO NOTHING RETURNING 1)
                UPDATE videos SET view_count = view_count + (SELECT count(*) FROM added) WHERE id = {videoId}
                """, ct);
        }
        var count = await db.Videos.Where(v => v.Id == videoId).Select(v => v.ViewCount).SingleAsync(ct);
        return new VideoResult<VideoViewCount>(new VideoViewCount(count));
    }

    // ---- Comments ----

    // Oldest first, 50 a page; others' held comments and blocked people's comments are left out.
    public async Task<VideoResult<ItemsPage<VideoCommentView>>> CommentsAsync(Guid userId, Guid videoId, string? after = null, CancellationToken ct = default)
    {
        var (video, refused) = await ReadableAsync(userId, videoId, ct);
        if (video is null) return Refused<ItemsPage<VideoCommentView>>(refused!.Value);
        var reader = await posts.ReaderAsync(userId, ct);

        var query = VisibleComments(reader).Where(c => c.VideoId == videoId);
        if (PostService.Cursor.Decode(after) is { } cur)
            query = query.Where(c => EF.Functions.GreaterThan(ValueTuple.Create(c.CreatedAt, c.Id), ValueTuple.Create(cur.At, cur.Id)));
        var rows = await query.OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).Take(CommentsPageSize + 1).ToListAsync(ct);
        var page = rows.Take(CommentsPageSize).ToList();
        var next = rows.Count > CommentsPageSize ? PostService.Cursor.Encode(page[^1].CreatedAt, page[^1].Id) : null;
        return new VideoResult<ItemsPage<VideoCommentView>>(new ItemsPage<VideoCommentView>(await ViewsAsync(userId, page, ct), next));
    }

    public async Task<VideoResult<VideoCommentView>> AddCommentAsync(Guid userId, Guid videoId, PostInput input, CancellationToken ct = default)
    {
        var (video, refused) = await ReadableAsync(userId, videoId, ct);
        if (video is null) return Refused<VideoCommentView>(refused!.Value);
        var reader = await posts.ReaderAsync(userId, ct);
        if (await CanWriteAsync(reader, video, ct) is { } cannot) return cannot.As<VideoCommentView>();

        var prep = await posts.PrepareAsync(input, VideoComment.MaxBodyLength, null, false, ct);
        if (prep.Error is { } prepError) return new VideoResult<VideoCommentView>(default, Map(prepError), prep.Details);

        var comment = new VideoComment
        {
            Id = Guid.NewGuid(), VideoId = videoId, AuthorId = userId, Body = prep.Text!, Status = prep.Status, CreatedAt = posts.Now(),
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await posts.HourlyLimitAsync("comments", userId, posts.RecentComments(userId), limits.Value.CommentsPerHour, ct) is { } limited)
            return new VideoResult<VideoCommentView>(default, VideoError.RateLimited, RetryAfter: limited.RetryAfter);
        db.VideoComments.Add(comment);
        await db.SaveChangesAsync(ct);
        if (comment.Status == ContentStatus.Published)
        {
            await AdjustCommentCountAsync(videoId, +1, ct);
            await NotifyUploaderAsync(video, userId, ct);
        }
        await tx.CommitAsync(ct);
        return new VideoResult<VideoCommentView>((await ViewsAsync(userId, [comment], ct))[0]);
    }

    public async Task<VideoResult<VideoCommentView>> EditCommentAsync(Guid userId, Guid commentId, PostInput input, CancellationToken ct = default)
    {
        var (comment, video, refused) = await ReadableCommentAsync(userId, commentId, ct);
        if (comment is null) return Refused<VideoCommentView>(refused!.Value);
        if (comment.AuthorId != userId) return VideoError.NotAuthor;
        var reader = await posts.ReaderAsync(userId, ct);
        if (await CanWriteAsync(reader, video!, ct) is { } cannot) return cannot.As<VideoCommentView>();

        var prep = await posts.PrepareAsync(input, VideoComment.MaxBodyLength, comment.Status, false, ct);
        if (prep.Error is { } prepError) return new VideoResult<VideoCommentView>(default, Map(prepError), prep.Details);

        var editedAt = posts.Now();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.VideoComments.Where(c => c.Id == commentId && c.DeletedAt == null && c.Status == comment.Status)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Body, prep.Text!).SetProperty(c => c.Status, prep.Status)
                .SetProperty(c => c.EditedAt, editedAt), ct);
        if (changed == 0) return VideoError.CommentNotFound;
        // Flagged on edit: it leaves the count until a Moderator approves it.
        if (comment.Status == ContentStatus.Published && prep.Status == ContentStatus.Pending) await AdjustCommentCountAsync(comment.VideoId, -1, ct);
        await tx.CommitAsync(ct);

        var updated = await db.VideoComments.AsNoTracking().SingleAsync(c => c.Id == commentId, ct);
        return new VideoResult<VideoCommentView>((await ViewsAsync(userId, [updated], ct))[0]);
    }

    // Only the writer can delete a comment (the uploader can't delete others', as for posts).
    public async Task<VideoResult<bool>> DeleteCommentAsync(Guid userId, Guid commentId, CancellationToken ct = default)
    {
        var (comment, _, refused) = await ReadableCommentAsync(userId, commentId, ct);
        if (comment is null) return Refused<bool>(refused!.Value);
        if (comment.AuthorId != userId) return VideoError.NotAuthor;

        var deletedAt = posts.Now();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.VideoComments.Where(c => c.Id == commentId && c.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.DeletedAt, deletedAt), ct);
        if (changed == 1 && comment.Status == ContentStatus.Published) await AdjustCommentCountAsync(comment.VideoId, -1, ct);
        await tx.CommitAsync(ct);
        return new VideoResult<bool>(true);
    }

    // ---- Likes ----

    public async Task<VideoResult<VideoLikeView>> SetVideoLikeAsync(Guid userId, Guid videoId, bool like, CancellationToken ct = default)
    {
        var (video, refused) = await ReadableAsync(userId, videoId, ct);
        if (video is null) return Refused<VideoLikeView>(refused!.Value);
        var reader = await posts.ReaderAsync(userId, ct);
        if (await CanWriteAsync(reader, video, ct) is { } cannot) return cannot.As<VideoLikeView>();
        var (count, mine) = await engagement.ChangeLikeAsync(LikeTarget.Video, videoId, userId, like, ct);
        return new VideoResult<VideoLikeView>(new VideoLikeView(videoId, count, mine));
    }

    public async Task<VideoResult<VideoCommentLikeView>> SetCommentLikeAsync(Guid userId, Guid commentId, bool like, CancellationToken ct = default)
    {
        var (comment, video, refused) = await ReadableCommentAsync(userId, commentId, ct);
        if (comment is null) return Refused<VideoCommentLikeView>(refused!.Value);
        // A held comment can't be liked (only its writer can see it).
        if (comment.Status != ContentStatus.Published) return VideoError.CommentNotFound;
        var reader = await posts.ReaderAsync(userId, ct);
        if (await CanWriteAsync(reader, video!, ct) is { } cannot) return cannot.As<VideoCommentLikeView>();
        var (count, mine) = await engagement.ChangeLikeAsync(LikeTarget.VideoComment, commentId, userId, like, ct);
        return new VideoResult<VideoCommentLikeView>(new VideoCommentLikeView(commentId, count, mine));
    }

    // ---- The checks ----

    private readonly record struct Refusal(VideoError Error, JoinCommunity? Join)
    {
        public VideoResult<T> As<T>() => new(default, Error, Join: Join);
    }

    private static VideoResult<T> Refused<T>(Refusal r) => r.As<T>();

    // A video this person may see (PublishingService.AccessAsync). NotAMember passes through with the
    // community; anything else is VideoNotFound, so nothing is revealed.
    private async Task<(Video? Video, Refusal? Refused)> ReadableAsync(Guid userId, Guid videoId, CancellationToken ct)
    {
        var video = await db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == videoId, ct);
        if (video is null) return (null, new Refusal(VideoError.VideoNotFound, null));
        var viewer = await publishing.ViewerAsync(userId, ct);
        if (await publishing.AccessAsync(viewer, video, watch: false, ct) is ({ } error, var join))
            return (null, error == VideoError.NotAMember ? new Refusal(error, join) : new Refusal(VideoError.VideoNotFound, null));
        return (video, null);
    }

    // A comment this person may see, on a video they may see: not deleted, not by someone blocked either
    // way, and published or their own. Anything else is CommentNotFound; NotAMember passes through.
    private async Task<(VideoComment? Comment, Video? Video, Refusal? Refused)> ReadableCommentAsync(Guid userId, Guid commentId, CancellationToken ct)
    {
        var notFound = new Refusal(VideoError.CommentNotFound, null);
        var comment = await db.VideoComments.AsNoTracking().SingleOrDefaultAsync(c => c.Id == commentId && c.DeletedAt == null, ct);
        if (comment is null) return (null, null, notFound);
        var (video, refused) = await ReadableAsync(userId, comment.VideoId, ct);
        if (video is null) return (null, null, refused!.Value.Error == VideoError.NotAMember ? refused : notFound);
        var reader = await posts.ReaderAsync(userId, ct);
        var visible = !reader.HiddenAuthors.Contains(comment.AuthorId) && (comment.Status == ContentStatus.Published || comment.AuthorId == userId);
        return visible ? (comment, video, null) : (null, null, notFound);
    }

    // Commenting and liking: only on a published video, by a member of its community who may write
    // (not suspended, verified email, current house rules), in a community that isn't archived.
    private async Task<Refusal?> CanWriteAsync(PostService.Reader reader, Video video, CancellationToken ct)
    {
        if (video.Status != VideoStatus.Published) return new Refusal(VideoError.NotPublished, null);
        var community = await posts.CommunityAsync(reader, video.CommunityId, ct);
        if (!reader.Memberships.Contains(video.CommunityId))
        {
            var name = await db.Communities.Where(c => c.Id == video.CommunityId).Select(c => c.Name).SingleAsync(ct);
            return community.Visible && !community.ReadOnly
                ? new Refusal(VideoError.NotAMember, new JoinCommunity(video.CommunityId, name))
                : new Refusal(VideoError.VideoNotFound, null);
        }
        return PostingRules.CanWrite(PostService.Facts(reader, true, community.ReadOnly)) is { } e ? new Refusal(Map(e), null) : null;
    }

    // The posting refusals a video write can hit, in the video API's codes.
    private static VideoError Map(PostingError e) => e switch
    {
        PostingError.AccountSuspended => VideoError.AccountSuspended,
        PostingError.EmailUnverified => VideoError.EmailUnverified,
        PostingError.HouseRulesNotAccepted or PostingError.HouseRulesOutdated => VideoError.HouseRulesNotAccepted,
        PostingError.ContentBlocked => VideoError.ContentBlocked,
        PostingError.PersonalDetailsWarning => VideoError.PersonalDetailsWarning,
        PostingError.BodyEmpty => VideoError.BodyEmpty,
        PostingError.BodyTooLong => VideoError.BodyTooLong,
        PostingError.NotAMember => VideoError.NotAMember,
        PostingError.RateLimited => VideoError.RateLimited,
        _ => VideoError.CommunityNotFound, // CommunityArchived, CommunityNotFound: the community is closed
    };

    private IQueryable<VideoComment> VisibleComments(PostService.Reader r)
    {
        var hidden = r.HiddenAuthors.ToList();
        return db.VideoComments.AsNoTracking().Where(c => c.DeletedAt == null && !hidden.Contains(c.AuthorId)
            && (c.Status == ContentStatus.Published || c.AuthorId == r.UserId));
    }

    private Task AdjustCommentCountAsync(Guid videoId, int by, CancellationToken ct) =>
        db.Videos.Where(v => v.Id == videoId)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.CommentCount, v => Math.Max(0, v.CommentCount + by)), ct);

    // "Someone commented on your video" (SPEC.md Sprint 5, "The bell"): not for the uploader's own
    // comments, and at most one unread per video (a filtered unique index; a second is skipped). The
    // commenter can see the video, so neither has blocked the other. In the caller's transaction.
    private async Task NotifyUploaderAsync(Video video, Guid commenterId, CancellationToken ct)
    {
        if (video.UploaderId == commenterId) return;
        var id = Guid.NewGuid();
        var now = time.GetUtcNow();
        var kind = nameof(NotificationKind.VideoCommented);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO notifications (id, user_id, kind, video_id, email, created_at)
            VALUES ({id}, {video.UploaderId}, {kind}, {video.Id}, false, {now})
            ON CONFLICT DO NOTHING
            """, ct);
    }

    private async Task<List<VideoCommentView>> ViewsAsync(Guid userId, IReadOnlyList<VideoComment> comments, CancellationToken ct)
    {
        var authors = await PublicProfile.ForUsersAsync(db, comments.Select(c => c.AuthorId), ct);
        var ids = comments.Select(c => c.Id).ToList();
        var liked = (await db.VideoCommentLikes.Where(l => l.UserId == userId && ids.Contains(l.CommentId))
            .Select(l => l.CommentId).ToListAsync(ct)).ToHashSet();
        return comments.Select(c => new VideoCommentView(
            c.Id, c.VideoId, authors[c.AuthorId], c.Body, c.CreatedAt, c.EditedAt, c.AuthorId == userId,
            c.Status == ContentStatus.Pending, c.LikeCount, liked.Contains(c.Id))).ToList();
    }
}
