using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Posting;

public record LikeView(Guid PostId, int LikeCount, bool IsLiked);

public record CommentLikeView(Guid CommentId, int LikeCount, bool IsLiked);

// What can be liked. Each has its own like table and count column, named in ChangeLikeAsync's fixed
// statements (never built from text). Videos and their comments are added here too.
public enum LikeTarget { Post, PostComment, Video, VideoComment }

// Likes (SPEC.md Sprint 4). Like is the only reaction. Liking twice, or unliking something you
// haven't liked, changes nothing. Each change is one SQL statement that adds or removes the row and
// adjusts the count by exactly the number of rows it changed, so two requests at once can't lose or
// double a count. Who may like follows the posting rules (PostService): the reader can see it, is a
// member who may write, and it's published. The rate limit is the per-person "likes" request limiter.
public class EngagementService(AppDbContext db, PostService posts, TimeProvider time)
{
    public Task<PostingResult<LikeView>> LikeAsync(Guid userId, Guid postId, CancellationToken ct = default) =>
        ChangePostAsync(userId, postId, like: true, ct);

    public Task<PostingResult<LikeView>> UnlikeAsync(Guid userId, Guid postId, CancellationToken ct = default) =>
        ChangePostAsync(userId, postId, like: false, ct);

    public Task<PostingResult<CommentLikeView>> LikeCommentAsync(Guid userId, Guid commentId, CancellationToken ct = default) =>
        ChangeCommentAsync(userId, commentId, like: true, ct);

    public Task<PostingResult<CommentLikeView>> UnlikeCommentAsync(Guid userId, Guid commentId, CancellationToken ct = default) =>
        ChangeCommentAsync(userId, commentId, like: false, ct);

    private async Task<PostingResult<LikeView>> ChangePostAsync(Guid userId, Guid postId, bool like, CancellationToken ct)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        var (post, error) = await posts.ReadablePostAsync(reader, postId, ct);
        if (post is null) return error!;
        if (await CanLikeAsync(reader, post.CommunityId, post.Status, ct) is { } refused) return refused;

        var (count, mine) = await ChangeLikeAsync(LikeTarget.Post, postId, userId, like, ct);
        return new PostingResult<LikeView>(new LikeView(postId, count, mine));
    }

    private async Task<PostingResult<CommentLikeView>> ChangeCommentAsync(Guid userId, Guid commentId, bool like, CancellationToken ct)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        var (comment, post, error) = await posts.ReadableCommentAsync(reader, commentId, ct);
        if (comment is null) return error!;
        if (await CanLikeAsync(reader, post!.CommunityId, post.Status, ct) is { } refused) return refused;
        if (PostingRules.CanLike(comment.Status) is not null) return PostingError.CommentNotFound;

        var (count, mine) = await ChangeLikeAsync(LikeTarget.PostComment, commentId, userId, like, ct);
        return new PostingResult<CommentLikeView>(new CommentLikeView(commentId, count, mine));
    }

    // The writer checks shared by every kind of like: a member who may write here, and a published parent item.
    internal async Task<PostingError?> CanLikeAsync(PostService.Reader reader, Guid communityId, Data.Entities.ContentStatus status, CancellationToken ct)
    {
        var community = await posts.CommunityAsync(reader, communityId, ct);
        return PostingRules.CanWrite(PostService.Facts(reader, true, community.ReadOnly)) ?? PostingRules.CanLike(status);
    }

    // Adds or removes one person's like and moves the count by the rows changed, in one statement.
    // Returns the count afterwards and whether this person now likes it.
    internal async Task<(int Count, bool Mine)> ChangeLikeAsync(LikeTarget target, Guid id, Guid userId, bool like, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % 10));
        FormattableString change = (target, like) switch
        {
            (LikeTarget.Post, true) => $"""
                WITH added AS (INSERT INTO post_likes (post_id, user_id, created_at) VALUES ({id}, {userId}, {now}) ON CONFLICT DO NOTHING RETURNING 1)
                UPDATE posts SET like_count = like_count + (SELECT count(*) FROM added) WHERE id = {id}
                """,
            (LikeTarget.Post, false) => $"""
                WITH removed AS (DELETE FROM post_likes WHERE post_id = {id} AND user_id = {userId} RETURNING 1)
                UPDATE posts SET like_count = like_count - (SELECT count(*) FROM removed) WHERE id = {id}
                """,
            (LikeTarget.PostComment, true) => $"""
                WITH added AS (INSERT INTO comment_likes (comment_id, user_id, created_at) VALUES ({id}, {userId}, {now}) ON CONFLICT DO NOTHING RETURNING 1)
                UPDATE post_comments SET like_count = like_count + (SELECT count(*) FROM added) WHERE id = {id}
                """,
            (LikeTarget.PostComment, false) => $"""
                WITH removed AS (DELETE FROM comment_likes WHERE comment_id = {id} AND user_id = {userId} RETURNING 1)
                UPDATE post_comments SET like_count = like_count - (SELECT count(*) FROM removed) WHERE id = {id}
                """,
            (LikeTarget.Video, true) => $"""
                WITH added AS (INSERT INTO video_likes (video_id, user_id, created_at) VALUES ({id}, {userId}, {now}) ON CONFLICT DO NOTHING RETURNING 1)
                UPDATE videos SET like_count = like_count + (SELECT count(*) FROM added) WHERE id = {id}
                """,
            (LikeTarget.Video, false) => $"""
                WITH removed AS (DELETE FROM video_likes WHERE video_id = {id} AND user_id = {userId} RETURNING 1)
                UPDATE videos SET like_count = like_count - (SELECT count(*) FROM removed) WHERE id = {id}
                """,
            (LikeTarget.VideoComment, true) => $"""
                WITH added AS (INSERT INTO video_comment_likes (comment_id, user_id, created_at) VALUES ({id}, {userId}, {now}) ON CONFLICT DO NOTHING RETURNING 1)
                UPDATE video_comments SET like_count = like_count + (SELECT count(*) FROM added) WHERE id = {id}
                """,
            (LikeTarget.VideoComment, false) => $"""
                WITH removed AS (DELETE FROM video_comment_likes WHERE comment_id = {id} AND user_id = {userId} RETURNING 1)
                UPDATE video_comments SET like_count = like_count - (SELECT count(*) FROM removed) WHERE id = {id}
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
        await db.Database.ExecuteSqlAsync(change, ct);

        return target switch
        {
            LikeTarget.Post => (await db.Posts.Where(p => p.Id == id).Select(p => p.LikeCount).SingleAsync(ct),
                await db.PostLikes.AnyAsync(l => l.PostId == id && l.UserId == userId, ct)),
            LikeTarget.PostComment => (await db.PostComments.Where(c => c.Id == id).Select(c => c.LikeCount).SingleAsync(ct),
                await db.CommentLikes.AnyAsync(l => l.CommentId == id && l.UserId == userId, ct)),
            LikeTarget.Video => (await db.Videos.Where(v => v.Id == id).Select(v => v.LikeCount).SingleAsync(ct),
                await db.VideoLikes.AnyAsync(l => l.VideoId == id && l.UserId == userId, ct)),
            LikeTarget.VideoComment => (await db.VideoComments.Where(c => c.Id == id).Select(c => c.LikeCount).SingleAsync(ct),
                await db.VideoCommentLikes.AnyAsync(l => l.CommentId == id && l.UserId == userId, ct)),
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
    }
}
