using Api.Auth;
using Api.Data.Entities;
using Api.Posting;
using Api.Profiles;
using Microsoft.AspNetCore.Identity;

namespace Api.Endpoints;

// Posts (SPEC.md Sprint 4): the feed, reading, creating, editing and deleting; comments; likes on posts
// and comments. Open to the community
// roles (the CommunityMember policy); PostService decides everything else. A post in a response has
// the author's display name only: never an email, a real name, a user id or anything about children.
public static class PostEndpoints
{
    public record PostRequest(string? Body, bool Confirmed = false);

    public record PostResponse(
        Guid Id, Guid CommunityId, PublicProfile Author, string Body, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt,
        int LikeCount, int CommentCount, bool IsLiked, bool IsMine, bool IsPending, bool IsLocked,
        bool IsRejected, string? RejectionReason, bool IsTeam);

    public record FeedResponse(IReadOnlyList<PostResponse> Items, string? NextCursor);

    public record CommentsResponse(IReadOnlyList<CommentView> Items, string? NextCursor);

    public static RouteGroupBuilder MapPostEndpoints(this RouteGroupBuilder api)
    {
        var feed = api.MapGroup("/communities/{communityId:guid}/posts").WithTags("Posts").RequireAuthorization(Policies.CommunityMember);
        feed.MapGet("", Feed);
        feed.MapPost("", Create);

        var posts = api.MapGroup("/posts").WithTags("Posts").RequireAuthorization(Policies.CommunityMember);
        posts.MapGet("/{postId:guid}", Get);
        posts.MapPut("/{postId:guid}", Edit);
        posts.MapDelete("/{postId:guid}", Delete);
        posts.MapGet("/{postId:guid}/comments", Comments);
        posts.MapPost("/{postId:guid}/comments", AddComment);
        posts.MapPut("/{postId:guid}/like", Like).RequireRateLimiting(RateLimitSettings.Likes);
        posts.MapDelete("/{postId:guid}/like", Unlike).RequireRateLimiting(RateLimitSettings.Likes);

        var comments = api.MapGroup("/comments").WithTags("Posts").RequireAuthorization(Policies.CommunityMember);
        comments.MapPut("/{commentId:guid}", EditComment);
        comments.MapDelete("/{commentId:guid}", DeleteComment);
        comments.MapPut("/{commentId:guid}/like", LikeComment).RequireRateLimiting(RateLimitSettings.Likes);
        comments.MapDelete("/{commentId:guid}/like", UnlikeComment).RequireRateLimiting(RateLimitSettings.Likes);

        // House rules (SPEC.md Sprint 4): accepting the current version is needed before posting or commenting.
        var rules = api.MapGroup("/house-rules").WithTags("Posts").RequireAuthorization(Policies.CommunityMember);
        rules.MapGet("", HouseRules);
        rules.MapPost("/accept", AcceptHouseRules);
        return api;
    }

    public record AcceptHouseRulesRequest(int Version);

    private static async Task<IResult> HouseRules(HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        return TypedResults.Ok(await service.HouseRulesAsync(userId, ct));
    }

    // POST /house-rules/accept { version }: 409 HouseRulesOutdated unless it's the current version. Repeating is fine.
    private static async Task<IResult> AcceptHouseRules(
        AcceptHouseRulesRequest request, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.AcceptHouseRulesAsync(userId, request.Version, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    // GET /communities/{communityId}/posts?cursor=: newest first, 20 at a time.
    private static async Task<IResult> Feed(
        Guid communityId, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.FeedAsync(userId, communityId, cursor, ct);
        return r.Ok ? TypedResults.Ok(new FeedResponse([.. r.Value!.Items.Select(ToResponse)], r.Value.NextCursor)) : Problem(r, ctx);
    }

    // POST /communities/{communityId}/posts { body, confirmed }
    private static async Task<IResult> Create(
        Guid communityId, PostRequest request, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.CreatePostAsync(userId, communityId, new PostInput(request.Body, request.Confirmed), ct);
        return r.Ok ? TypedResults.Created($"/api/v1/posts/{r.Value!.Id}", ToResponse(r.Value)) : Problem(r, ctx);
    }

    // GET /posts/{postId}
    private static async Task<IResult> Get(Guid postId, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.GetPostAsync(userId, postId, ct);
        return r.Ok ? TypedResults.Ok(ToResponse(r.Value!)) : Problem(r, ctx);
    }

    // PUT /posts/{postId} { body, confirmed }: the author only; screened again.
    private static async Task<IResult> Edit(
        Guid postId, PostRequest request, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.EditPostAsync(userId, postId, new PostInput(request.Body, request.Confirmed), ct);
        return r.Ok ? TypedResults.Ok(ToResponse(r.Value!)) : Problem(r, ctx);
    }

    // DELETE /posts/{postId}: the author only; hidden at once.
    private static async Task<IResult> Delete(Guid postId, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.DeletePostAsync(userId, postId, ct);
        return r.Ok ? TypedResults.NoContent() : Problem(r, ctx);
    }

    // GET /posts/{postId}/comments?cursor=: oldest first, 50 at a time.
    private static async Task<IResult> Comments(
        Guid postId, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.CommentsAsync(userId, postId, cursor, ct);
        return r.Ok ? TypedResults.Ok(new CommentsResponse(r.Value!.Items, r.Value.NextCursor)) : Problem(r, ctx);
    }

    // POST /posts/{postId}/comments { body, confirmed }: screened; rate-limited in PostService.
    private static async Task<IResult> AddComment(
        Guid postId, PostRequest request, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.AddCommentAsync(userId, postId, new PostInput(request.Body, request.Confirmed), ct);
        return r.Ok ? TypedResults.Created($"/api/v1/comments/{r.Value!.Id}", r.Value) : Problem(r, ctx);
    }

    // PUT /comments/{commentId} { body, confirmed }: the author only; screened again.
    private static async Task<IResult> EditComment(
        Guid commentId, PostRequest request, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.EditCommentAsync(userId, commentId, new PostInput(request.Body, request.Confirmed), ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    // DELETE /comments/{commentId}: the author only.
    private static async Task<IResult> DeleteComment(Guid commentId, HttpContext ctx, UserManager<User> users, PostService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.DeleteCommentAsync(userId, commentId, ct);
        return r.Ok ? TypedResults.NoContent() : Problem(r, ctx);
    }

    // PUT / DELETE /posts/{postId}/like: liking twice or unliking twice changes nothing.
    private static async Task<IResult> Like(Guid postId, HttpContext ctx, UserManager<User> users, EngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.LikeAsync(userId, postId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> Unlike(Guid postId, HttpContext ctx, UserManager<User> users, EngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.UnlikeAsync(userId, postId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    // PUT / DELETE /comments/{commentId}/like
    private static async Task<IResult> LikeComment(Guid commentId, HttpContext ctx, UserManager<User> users, EngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.LikeCommentAsync(userId, commentId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    private static async Task<IResult> UnlikeComment(Guid commentId, HttpContext ctx, UserManager<User> users, EngagementService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.UnlikeCommentAsync(userId, commentId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r, ctx);
    }

    internal static PostResponse ToResponse(PostView p) => new(
        p.Id, p.CommunityId, p.Author, p.Body, p.CreatedAt, p.EditedAt, p.LikeCount, p.CommentCount, p.IsLiked, p.IsMine,
        p.IsPending, p.IsLocked, p.IsRejected, p.RejectionReason, p.IsTeam);

    // One problem+json shape for every posting refusal: the title is the code (e.g. "NotAMember").
    // NotAMember adds communityId; PersonalDetailsWarning adds the kinds found ("PhoneNumber", ...).
    // Detail text is fixed per code, so it never repeats what the person wrote.
    public static IResult Problem<T>(PostingResult<T> r, HttpContext ctx)
    {
        var error = r.Error!.Value;
        var extensions = new Dictionary<string, object?>();
        if (error == PostingError.RateLimited && r.RetryAfter is { } wait)
        {
            var seconds = (int)Math.Ceiling(wait.TotalSeconds);
            ctx.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            extensions["retryAfterSeconds"] = seconds;
        }
        if (error == PostingError.NotAMember && r.CommunityId is { } communityId) extensions["communityId"] = communityId;
        if (error == PostingError.PersonalDetailsWarning) extensions["personalDetails"] = r.Details?.Select(d => d.ToString()).ToArray() ?? [];
        return TypedResults.Problem(Detail(error), statusCode: Status(error), title: PostingRules.Code(error), extensions: extensions);
    }

    public static int Status(PostingError e) => e switch
    {
        PostingError.BodyEmpty or PostingError.BodyTooLong or PostingError.ReasonTooLong => StatusCodes.Status400BadRequest,
        PostingError.CommunityNotFound or PostingError.PostNotFound or PostingError.CommentNotFound => StatusCodes.Status404NotFound,
        PostingError.ContentBlocked or PostingError.PersonalDetailsWarning => StatusCodes.Status422UnprocessableEntity,
        PostingError.PostLocked or PostingError.PostAwaitingReview or PostingError.HouseRulesOutdated or PostingError.PostRejected
            or PostingError.NotAwaitingReview or PostingError.ChangedDuringReview => StatusCodes.Status409Conflict,
        PostingError.RateLimited => StatusCodes.Status429TooManyRequests,
        _ => StatusCodes.Status403Forbidden,
    };

    private static string Detail(PostingError e) => e switch
    {
        PostingError.CommunityNotFound => "Community not found.",
        PostingError.PostNotFound => "This post isn't available.",
        PostingError.CommentNotFound => "This comment isn't available.",
        PostingError.NotAMember => "Only members of this community can see or add posts. Join the community first.",
        PostingError.CommunityArchived => "This community is archived, so it can be read but not added to.",
        PostingError.AccountSuspended => "Your account is suspended, so you can't post right now.",
        PostingError.EmailUnverified => "Verify your email address to post.",
        PostingError.HouseRulesNotAccepted => "Read and accept the house rules to post.",
        PostingError.HouseRulesOutdated => "The house rules have changed. Read the latest version first.",
        PostingError.NotAuthor => "Only the person who wrote this can change it.",
        PostingError.NotModerator => "Only Moderators and Admins can do this.",
        PostingError.BodyEmpty => "Write something first.",
        PostingError.BodyTooLong => "That's too long. Shorten it and try again.",
        PostingError.ContentBlocked => "This can't be posted because it breaks the house rules.",
        PostingError.PersonalDetailsWarning => "This looks like it includes personal details (a phone number, email or address). Post it anyway?",
        PostingError.PostLocked => "This post is locked, so it can't take new comments.",
        PostingError.PostAwaitingReview => "This post is waiting for review.",
        PostingError.CannotBlockSelf => "You can't block yourself.",
        PostingError.CannotBlockTeam => "Community Team posts can't be blocked. Report it if something is wrong.",
        PostingError.PostRejected => "This post wasn't approved by the moderators.",
        PostingError.NotAwaitingReview => "This post isn't waiting for review any more.",
        PostingError.ChangedDuringReview => "The writer changed this post while you were reviewing it. Look at the new version.",
        PostingError.CannotReviewOwn => "You can't review your own post.",
        PostingError.ReasonTooLong => "Keep the reason to 500 characters or fewer.",
        PostingError.RateLimited => "You've posted a lot in the last hour. Take a break and try again later.",
        _ => "This can't be done.",
    };
}
