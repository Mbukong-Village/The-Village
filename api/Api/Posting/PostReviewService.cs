using Api.Audit;
using Api.Data;
using Api.Data.Entities;
using Api.Images;
using Api.Profiles;
using Microsoft.EntityFrameworkCore;

namespace Api.Posting;

// One post waiting for review, as a Moderator sees it: the text (that is what they review), where it
// was posted, the writer's display name only, and whether screening flagged it.
public record ReviewItem(
    Guid Id, Guid CommunityId, string CommunityName, PublicProfile Author, string Body,
    DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, DateTimeOffset SubmittedAt, bool FlaggedByScreening,
    IReadOnlyList<ImageView>? Images = null);

public record ReviewDecision(Guid PostId, string Status);

// One comment waiting for review: as for posts, plus the post it answers (its text, for context).
public record CommentReviewItem(
    Guid Id, Guid PostId, Guid CommunityId, string CommunityName, PublicProfile Author, string Body, string PostBody,
    DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, DateTimeOffset SubmittedAt, bool FlaggedByScreening,
    IReadOnlyList<ImageView> Images);

public record CommentReviewDecision(Guid CommentId, string Status);

/*
 * The review queue (SPEC.md Sprint 4, "Review before publishing"). Moderators and Admins see every
 * post waiting for review, oldest first, and approve or reject it. A decision names the version the
 * Moderator saw (SubmittedAt): if the writer edited it since, it's refused with ChangedDuringReview.
 * Each decision is written to audit_log in the same transaction, without the post's text or the reason.
 */
public class PostReviewService(AppDbContext db, PostService posts, AuditLog audit, TimeProvider time, ContentImageService images)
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
        var pictures = await images.ForPostsAsync(page.Where(r => r.Post.ImageCount > 0).Select(r => r.Post.Id).ToList(), ct);
        var items = page.Select(r => new ReviewItem(
            r.Post.Id, r.Post.CommunityId, r.CommunityName, authors[r.Post.AuthorId], r.Post.Body, r.Post.CreatedAt,
            r.Post.EditedAt, r.Post.SubmittedAt!.Value, r.Post.FlaggedByScreening, pictures.GetValueOrDefault(r.Post.Id) ?? [])).ToList();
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

    // ---- Comments (with a picture, or flagged by screening) ----

    public async Task<PostingResult<ItemsPage<CommentReviewItem>>> CommentQueueAsync(Guid userId, string? cursor = null, CancellationToken ct = default)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        if (!reader.IsModerator) return PostingError.NotModerator;

        var query = db.PostComments.AsNoTracking().Where(c => c.Status == ContentStatus.Pending && c.DeletedAt == null && c.SubmittedAt != null);
        if (PostService.Cursor.Decode(cursor) is { } cur)
            query = query.Where(c => EF.Functions.GreaterThan(ValueTuple.Create(c.SubmittedAt!.Value, c.Id), ValueTuple.Create(cur.At, cur.Id)));
        // A comment on a deleted post isn't shown to anyone, so it isn't reviewed either.
        var rows = await query
            .Join(db.Posts.Where(p => p.DeletedAt == null), c => c.PostId, p => p.Id, (c, p) => new { Comment = c, p.CommunityId, PostBody = p.Body })
            .Join(db.Communities, x => x.CommunityId, co => co.Id, (x, co) => new { x.Comment, x.CommunityId, x.PostBody, CommunityName = co.Name })
            .OrderBy(r => r.Comment.SubmittedAt).ThenBy(r => r.Comment.Id).Take(QueuePageSize + 1)
            .ToListAsync(ct);
        var page = rows.Take(QueuePageSize).ToList();
        var authors = await PublicProfile.ForUsersAsync(db, page.Select(r => r.Comment.AuthorId), ct);
        var pictures = await images.ForCommentsAsync(page.Where(r => r.Comment.ImageCount > 0).Select(r => r.Comment.Id).ToList(), ct);
        var items = page.Select(r => new CommentReviewItem(
            r.Comment.Id, r.Comment.PostId, r.CommunityId, r.CommunityName, authors[r.Comment.AuthorId], r.Comment.Body, r.PostBody,
            r.Comment.CreatedAt, r.Comment.EditedAt, r.Comment.SubmittedAt!.Value, r.Comment.FlaggedByScreening,
            pictures.GetValueOrDefault(r.Comment.Id) ?? [])).ToList();
        var next = rows.Count > QueuePageSize ? PostService.Cursor.Encode(page[^1].Comment.SubmittedAt!.Value, page[^1].Comment.Id) : null;
        return new PostingResult<ItemsPage<CommentReviewItem>>(new ItemsPage<CommentReviewItem>(items, next));
    }

    public Task<PostingResult<CommentReviewDecision>> ApproveCommentAsync(Guid userId, Guid commentId, DateTimeOffset seen, CancellationToken ct = default) =>
        DecideCommentAsync(userId, commentId, seen, ContentStatus.Published, null, ct);

    public async Task<PostingResult<CommentReviewDecision>> RejectCommentAsync(
        Guid userId, Guid commentId, DateTimeOffset seen, string? reason, CancellationToken ct = default)
    {
        var cleaned = PostingRules.CleanReason(reason);
        if (cleaned.Error is { } e) return e;
        return await DecideCommentAsync(userId, commentId, seen, ContentStatus.Rejected, cleaned.Text, ct);
    }

    // As for posts. Approving adds it to its post's comment count, in the same transaction.
    private async Task<PostingResult<CommentReviewDecision>> DecideCommentAsync(
        Guid userId, Guid commentId, DateTimeOffset seen, ContentStatus decision, string? reason, CancellationToken ct)
    {
        var reader = await posts.ReaderAsync(userId, ct);
        var comment = await db.PostComments.AsNoTracking().Where(c => c.Id == commentId)
            .Select(c => new { c.AuthorId, c.Status, c.DeletedAt, c.SubmittedAt, c.PostId }).SingleOrDefaultAsync(ct);
        if (comment is null) return reader.IsModerator ? PostingError.CommentNotFound : PostingError.NotModerator;
        if (PostingRules.CanReview(reader.IsModerator, userId, comment.AuthorId, comment.Status, comment.DeletedAt is not null, comment.SubmittedAt, seen)
            is { } refused) return refused == PostingError.PostNotFound ? PostingError.CommentNotFound : refused;

        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.PostComments
            .Where(c => c.Id == commentId && c.Status == ContentStatus.Pending && c.DeletedAt == null && c.SubmittedAt == seen)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, decision).SetProperty(c => c.ReviewedAt, now)
                .SetProperty(c => c.ReviewedById, userId).SetProperty(c => c.RejectionReason, reason), ct);
        if (changed == 0)
        {
            var current = await db.PostComments.AsNoTracking().Where(c => c.Id == commentId).Select(c => new { c.Status, c.DeletedAt }).SingleAsync(ct);
            return current.DeletedAt is not null ? PostingError.CommentNotFound
                : current.Status != ContentStatus.Pending ? PostingError.NotAwaitingReview
                : PostingError.ChangedDuringReview;
        }
        if (decision == ContentStatus.Published)
            await db.Posts.Where(p => p.Id == comment.PostId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CommentCount, p => p.CommentCount + 1), ct);
        audit.Record(userId, decision == ContentStatus.Published ? AuditActions.CommentApproved : AuditActions.CommentRejected,
            "comment", commentId, new { postId = comment.PostId, withReason = reason is not null });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new PostingResult<CommentReviewDecision>(new CommentReviewDecision(commentId, decision == ContentStatus.Published ? "published" : "rejected"));
    }
}
