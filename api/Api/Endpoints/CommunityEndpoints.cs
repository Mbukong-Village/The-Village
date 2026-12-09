using Api.Auth;
using Api.Communities;
using Api.Data.Entities;
using Api.Journey;
using Microsoft.AspNetCore.Identity;

namespace Api.Endpoints;

// Browse, search, detail and suggestions for any signed-in user (Parents, Mentors and Specialists).
// Responses carry member counts and the caller's own status only, never who the members are.
public static class CommunityEndpoints
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;
    public const int MinSearchLength = 2;
    public const int MaxSearchLength = 100;

    public static RouteGroupBuilder MapCommunityEndpoints(this RouteGroupBuilder api)
    {
        var communities = api.MapGroup("/communities").WithTags("Communities").RequireAuthorization(Policies.CommunityMember);
        communities.MapGet("", Browse);
        communities.MapGet("/mine", Mine);
        communities.MapGet("/suggested", Suggested);
        communities.MapGet("/{id:guid}", Get);
        communities.MapPost("/{id:guid}/join", Join).RequireRateLimiting(RateLimitSettings.Membership);
        communities.MapPost("/{id:guid}/leave", Leave).RequireRateLimiting(RateLimitSettings.Membership);
        return api;
    }

    // GET /communities?kind=&q=&ageRange=&page=&pageSize=
    private static async Task<IResult> Browse(
        HttpContext ctx, UserManager<User> users, CommunityService service, CancellationToken ct,
        string? kind = null, string? q = null, string? ageRange = null, int page = 1, int pageSize = DefaultPageSize)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();

        var errors = new Dictionary<string, string[]>();
        CommunityKind? kindFilter = kind?.ToLowerInvariant() switch
        {
            null or "" => null,
            "monthly" => CommunityKind.Monthly,
            "topic" => CommunityKind.Topic,
            _ => null,
        };
        if (!string.IsNullOrEmpty(kind) && kindFilter is null) errors["kind"] = ["Kind must be monthly or topic."];

        var search = q?.Trim();
        if (!string.IsNullOrEmpty(search) && search.Length is < MinSearchLength or > MaxSearchLength)
            errors["q"] = [$"Search with {MinSearchLength} to {MaxSearchLength} characters."];

        var range = string.IsNullOrEmpty(ageRange) ? null : ageRange;
        if (range is not null && AgeCalculationEngine.AgeRanges.All(r => r.Key != range))
            errors["ageRange"] = [$"Age range must be one of: {string.Join(", ", AgeCalculationEngine.AgeRanges.Select(r => r.Key))}."];
        if (errors.Count > 0) return TypedResults.ValidationProblem(errors);

        var viewer = await service.ViewerAsync(userId, ct);
        return TypedResults.Ok(await service.BrowseAsync(
            viewer, kindFilter, search, range, Math.Max(page, 1), Math.Clamp(pageSize, 1, MaxPageSize), ct));
    }

    // GET /communities/{id}
    private static async Task<IResult> Get(
        Guid id, HttpContext ctx, UserManager<User> users, CommunityService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var viewer = await service.ViewerAsync(userId, ct);
        return await service.GetAsync(viewer, id, ct) is { } view
            ? TypedResults.Ok(view)
            : NotFound();
    }

    // POST /communities/{id}/join
    private static async Task<IResult> Join(
        Guid id, HttpContext ctx, UserManager<User> users, CommunityService service, CancellationToken ct) =>
        Guid.TryParse(users.GetUserId(ctx.User), out var userId)
            ? ToResult(await service.JoinAsync(userId, id, ct))
            : TypedResults.Unauthorized();

    // POST /communities/{id}/leave
    private static async Task<IResult> Leave(
        Guid id, HttpContext ctx, UserManager<User> users, CommunityService service, CancellationToken ct) =>
        Guid.TryParse(users.GetUserId(ctx.User), out var userId)
            ? ToResult(await service.LeaveAsync(userId, id, ct))
            : TypedResults.Unauthorized();

    private static IResult ToResult(MembershipResult r) => r.Outcome switch
    {
        MembershipOutcome.Ok => TypedResults.Ok(r.View),
        MembershipOutcome.NotFound => NotFound(),
        MembershipOutcome.AgeMismatch => TypedResults.Problem(
            "This community is for parents of children of a different age.", statusCode: StatusCodes.Status409Conflict,
            title: "age_mismatch"),
        // Archived communities are "not found" to members (MembershipRules refuses them as well).
        _ => NotFound(),
    };

    private static IResult NotFound() =>
        TypedResults.Problem("Community not found.", statusCode: StatusCodes.Status404NotFound, title: "community_not_found");

    // GET /communities/mine
    private static async Task<IResult> Mine(
        HttpContext ctx, UserManager<User> users, CommunityService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var viewer = await service.ViewerAsync(userId, ct);
        return TypedResults.Ok(new { items = await service.MineAsync(viewer, ct) });
    }

    // GET /communities/suggested
    private static async Task<IResult> Suggested(
        HttpContext ctx, UserManager<User> users, CommunityService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var viewer = await service.ViewerAsync(userId, ct);
        return TypedResults.Ok(new { items = await service.SuggestedAsync(viewer, ct) });
    }
}
