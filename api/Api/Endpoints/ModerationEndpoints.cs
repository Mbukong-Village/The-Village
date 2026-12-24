using Api.Auth;
using Api.Data.Entities;
using Api.Posting;
using Microsoft.AspNetCore.Identity;

namespace Api.Endpoints;

// The review queue (SPEC.md Sprint 4): Moderators and Admins only (the ModeratorOnly policy).
public static class ModerationEndpoints
{
    public record ReviewQueueResponse(IReadOnlyList<ReviewItem> Items, string? NextCursor);
    /** submittedAt: the version reviewed, as the queue gave it. */
    public record ApproveRequest(DateTimeOffset SubmittedAt);
    public record RejectRequest(DateTimeOffset SubmittedAt, string? Reason = null);
    public record CommentQueueResponse(IReadOnlyList<CommentReviewItem> Items, string? NextCursor);

    public static RouteGroupBuilder MapModerationEndpoints(this RouteGroupBuilder api)
    {
        var review = api.MapGroup("/moderation/posts").WithTags("Moderation").RequireAuthorization(Policies.ModeratorOnly);
        review.MapGet("", Queue);
        review.MapPost("/{postId:guid}/approve", Approve);
        review.MapPost("/{postId:guid}/reject", Reject);

        var comments = api.MapGroup("/moderation/comments").WithTags("Moderation").RequireAuthorization(Policies.ModeratorOnly);
        comments.MapGet("", CommentQueue);
        comments.MapPost("/{commentId:guid}/approve", ApproveComment);
        comments.MapPost("/{commentId:guid}/reject", RejectComment);
        return api;
    }

    // GET /moderation/posts?cursor=: posts waiting for review, oldest first, 20 at a time.
    private static async Task<IResult> Queue(
        HttpContext ctx, UserManager<User> users, PostReviewService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.QueueAsync(userId, cursor, ct);
        return r.Ok ? TypedResults.Ok(new ReviewQueueResponse(r.Value!.Items, r.Value.NextCursor)) : PostEndpoints.Problem(r, ctx);
    }

    // POST /moderation/posts/{postId}/approve { submittedAt }: publishes it.
    private static async Task<IResult> Approve(
        Guid postId, ApproveRequest request, HttpContext ctx, UserManager<User> users, PostReviewService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.ApproveAsync(userId, postId, request.SubmittedAt, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : PostEndpoints.Problem(r, ctx);
    }

    // POST /moderation/posts/{postId}/reject { submittedAt, reason? }: only its writer sees it, as "Not approved".
    private static async Task<IResult> Reject(
        Guid postId, RejectRequest request, HttpContext ctx, UserManager<User> users, PostReviewService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.RejectAsync(userId, postId, request.SubmittedAt, request.Reason, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : PostEndpoints.Problem(r, ctx);
    }

    // GET /moderation/comments?cursor=: comments waiting for review (with a picture, or flagged), oldest first.
    private static async Task<IResult> CommentQueue(
        HttpContext ctx, UserManager<User> users, PostReviewService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.CommentQueueAsync(userId, cursor, ct);
        return r.Ok ? TypedResults.Ok(new CommentQueueResponse(r.Value!.Items, r.Value.NextCursor)) : PostEndpoints.Problem(r, ctx);
    }

    // POST /moderation/comments/{commentId}/approve { submittedAt }
    private static async Task<IResult> ApproveComment(
        Guid commentId, ApproveRequest request, HttpContext ctx, UserManager<User> users, PostReviewService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.ApproveCommentAsync(userId, commentId, request.SubmittedAt, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : PostEndpoints.Problem(r, ctx);
    }

    // POST /moderation/comments/{commentId}/reject { submittedAt, reason? }
    private static async Task<IResult> RejectComment(
        Guid commentId, RejectRequest request, HttpContext ctx, UserManager<User> users, PostReviewService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.RejectCommentAsync(userId, commentId, request.SubmittedAt, request.Reason, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : PostEndpoints.Problem(r, ctx);
    }
}
