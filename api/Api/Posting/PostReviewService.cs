using Api.Audit;
using Api.Data;
using Api.Data.Entities;
using Api.Profiles;
using Microsoft.EntityFrameworkCore;

namespace Api.Posting;

// One post waiting for review, as a Moderator sees it: the text (that is what they review), where it
// was posted, the writer's display name only, and whether screening flagged it.
public record ReviewItem(
    Guid Id, Guid CommunityId, string CommunityName, PublicProfile Author, string Body,
    DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, DateTimeOffset SubmittedAt, bool FlaggedByScreening);

public record ReviewDecision(Guid PostId, string Status);

/*
 * The review queue (SPEC.md Sprint 4, "Review before publishing"). Moderators and Admins see every
 * post waiting for review, oldest first, and approve or reject it. A decision names the version the
 * Moderator saw (SubmittedAt): if the writer edited it since, it's refused with ChangedDuringReview.
 * Each decision is written to audit_log in the same transaction, without the post's text or the reason.
 */
public class PostReviewService(AppDbContext db, PostService posts, AuditLog audit, TimeProvider time)
{
    public const int QueuePageSize = 20;

    public async Task<PostingResult<ItemsPage<ReviewItem>>> QueueAsync(Guid userId, string? cursor = null, CancellationToken ct = default)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        if (!reader.IsModerator) return PostingError.NotModerator;

        var query = db.Posts.AsNoTracking().Where(p => p.Status == ContentStatus.Pending && p.DeletedAt == null && p.SubmittedAt != null);
        if (PostService.Cursor.Decode(cursor) is { } c)
            query = query.Where(p => EF.Functions.GreaterThan(ValueTuple.Create(p.SubmittedAt!.Value, p.Id), ValueTuple.Create(c.At, c.Id)));
        var rows = await query
            .Join(db.Communities, p => p.CommunityId, c => c.Id, (p, c) => new { Post = p, CommunityName = c.Name })
            .OrderBy(r => r.Post.SubmittedAt).ThenBy(r => r.Post.Id).Take(QueuePageSize + 1)
            .ToListAsync(ct);
        var page = rows.Take(QueuePageSize).ToList();
        var authors = await PublicProfile.ForUsersAsync(db, page.Select(r => r.Post.AuthorId), ct);
        var items = page.Select(r => new ReviewItem(
            r.Post.Id, r.Post.CommunityId, r.CommunityName, authors[r.Post.AuthorId], r.Post.Body, r.Post.CreatedAt,
            r.Post.EditedAt, r.Post.SubmittedAt!.Value, r.Post.FlaggedByScreening)).ToList();
        var next = rows.Count > QueuePageSize ? PostService.Cursor.Encode(page[^1].Post.SubmittedAt!.Value, page[^1].Post.Id) : null;
        return new PostingResult<ItemsPage<ReviewItem>>(new ItemsPage<ReviewItem>(items, next));
    }

    public Task<PostingResult<ReviewDecision>> ApproveAsync(Guid userId, Guid postId, DateTimeOffset seenSubmittedAt, CancellationToken ct = default) =>
        DecideAsync(userId, postId, seenSubmittedAt, ContentStatus.Published, null, ct);

    public async Task<PostingResult<ReviewDecision>> RejectAsync(
        Guid userId, Guid postId, DateTimeOffset seenSubmittedAt, string? reason, CancellationToken ct = default)
    {
        var cleaned = PostingRules.CleanReason(reason);
        if (cleaned.Error is { } e) return e;
        return await DecideAsync(userId, postId, seenSubmittedAt, ContentStatus.Rejected, cleaned.Text, ct);
    }

    private async Task<PostingResult<ReviewDecision>> DecideAsync(
        Guid userId, Guid postId, DateTimeOffset seen, ContentStatus decision, string? reason, CancellationToken ct)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        var post = await db.Posts.AsNoTracking().Where(p => p.Id == postId)
            .Select(p => new { p.AuthorId, p.Status, p.DeletedAt, p.SubmittedAt, p.CommunityId }).SingleOrDefaultAsync(ct);
        if (post is null) return reader.IsModerator ? PostingError.PostNotFound : PostingError.NotModerator;
        if (PostingRules.CanReview(reader.IsModerator, userId, post.AuthorId, post.Status, post.DeletedAt is not null, post.SubmittedAt, seen)
            is { } refused) return refused;

        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Only the version the Moderator saw, still pending: an edit or another Moderator's decision
        // since then changes nothing here.
        var changed = await db.Posts
            .Where(p => p.Id == postId && p.Status == ContentStatus.Pending && p.DeletedAt == null && p.SubmittedAt == seen)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, decision).SetProperty(p => p.ReviewedAt, now)
                .SetProperty(p => p.ReviewedById, userId).SetProperty(p => p.RejectionReason, reason), ct);
        if (changed == 0)
        {
            var current = await db.Posts.AsNoTracking().Where(p => p.Id == postId).Select(p => new { p.Status, p.DeletedAt }).SingleAsync(ct);
            return current.DeletedAt is not null ? PostingError.PostNotFound
                : current.Status != ContentStatus.Pending ? PostingError.NotAwaitingReview
                : PostingError.ChangedDuringReview;
        }
        audit.Record(userId, decision == ContentStatus.Published ? AuditActions.PostApproved : AuditActions.PostRejected,
            "post", postId, new { communityId = post.CommunityId, withReason = reason is not null });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new PostingResult<ReviewDecision>(new ReviewDecision(postId, decision == ContentStatus.Published ? "published" : "rejected"));
    }
}
