using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Posting;

public record LikeView(Guid PostId, int LikeCount, bool IsLiked);

// Likes (SPEC.md Sprint 4). Like is the only reaction. Liking twice, or unliking something you
// haven't liked, changes nothing. Each change is one SQL statement that adds or removes the row and
// adjusts like_count by exactly the number of rows it changed, so two requests at once can't lose or
// double a count. Who may like follows the posting rules (PostService).
public class EngagementService(AppDbContext db, PostService posts, TimeProvider time)
{
    public Task<PostingResult<LikeView>> LikeAsync(Guid userId, Guid postId, CancellationToken ct = default) =>
        ChangeAsync(userId, postId, like: true, ct);

    public Task<PostingResult<LikeView>> UnlikeAsync(Guid userId, Guid postId, CancellationToken ct = default) =>
        ChangeAsync(userId, postId, like: false, ct);

    private async Task<PostingResult<LikeView>> ChangeAsync(Guid userId, Guid postId, bool like, CancellationToken ct)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        var (post, error) = await posts.ReadablePostAsync(reader, postId, ct);
        if (post is null) return error!;
        var community = await posts.CommunityAsync(reader, post.CommunityId, ct);
        if (PostingRules.CanWrite(PostService.Facts(reader, true, community.ReadOnly)) is { } writeError) return writeError;
        if (PostingRules.CanLike(post.Status) is { } likeError) return likeError;

        var now = time.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % 10));
        if (like)
            await db.Database.ExecuteSqlAsync($"""
                WITH added AS (
                    INSERT INTO post_likes (post_id, user_id, created_at) VALUES ({postId}, {userId}, {now})
                    ON CONFLICT DO NOTHING RETURNING 1)
                UPDATE posts SET like_count = like_count + (SELECT count(*) FROM added) WHERE id = {postId}
                """, ct);
        else
            await db.Database.ExecuteSqlAsync($"""
                WITH removed AS (
                    DELETE FROM post_likes WHERE post_id = {postId} AND user_id = {userId} RETURNING 1)
                UPDATE posts SET like_count = like_count - (SELECT count(*) FROM removed) WHERE id = {postId}
                """, ct);

        var count = await db.Posts.Where(p => p.Id == postId).Select(p => p.LikeCount).SingleAsync(ct);
        var mine = await db.PostLikes.AnyAsync(l => l.PostId == postId && l.UserId == userId, ct);
        return new PostingResult<LikeView>(new LikeView(postId, count, mine));
    }
}
