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

    public static RouteGroupBuilder MapModerationEndpoints(this RouteGroupBuilder api)
    {
        var review = api.MapGroup("/moderation/posts").WithTags("Moderation").RequireAuthorization(Policies.ModeratorOnly);
        review.MapGet("", Queue);
        review.MapPost("/{postId:guid}/approve", Approve);
        review.MapPost("/{postId:guid}/reject", Reject);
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
}
