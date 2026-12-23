using Api.Auth;
using Api.Data.Entities;
using Api.Posting;
using Api.Sessions;
using Microsoft.AspNetCore.Identity;

namespace Api.Endpoints;

// Live sessions (SPEC.md Sprint 6): create, list, read, change, cancel. Needs a community role;
// SessionService checks who may host. Detail text is fixed per error code, so it never repeats a title.
public static class SessionEndpoints
{
    public record CreateSessionRequest(
        Guid CommunityId, string? Title, string? Description, DateTimeOffset StartsAt, int DurationMinutes, int Capacity, bool Confirmed = false);
    public record ChangeSessionRequest(
        string? Title, string? Description, DateTimeOffset? StartsAt, int? DurationMinutes, int? Capacity, bool Confirmed = false);
    public record SessionPageResponse(IReadOnlyList<SessionView> Items, string? NextCursor);

    public static RouteGroupBuilder MapSessionEndpoints(this RouteGroupBuilder api)
    {
        var sessions = api.MapGroup("/sessions").WithTags("Sessions").RequireAuthorization(Policies.CommunityMember);
        sessions.MapPost("", Create);
        sessions.MapGet("/{sessionId:guid}", Get);
        sessions.MapPatch("/{sessionId:guid}", Change);
        sessions.MapPost("/{sessionId:guid}/cancel", Cancel);
        sessions.MapPost("/{sessionId:guid}/registration", Register).RequireRateLimiting(RateLimitSettings.Membership);
        sessions.MapDelete("/{sessionId:guid}/registration", Leave).RequireRateLimiting(RateLimitSettings.Membership);
        api.MapGet("/communities/{communityId:guid}/sessions", Community).WithTags("Sessions").RequireAuthorization(Policies.CommunityMember);
        return api;
    }

    private static async Task<IResult> Create(CreateSessionRequest request, HttpContext ctx, UserManager<User> users, SessionService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.CreateAsync(userId, new SessionInput(
            request.CommunityId, request.Title, request.Description, request.StartsAt, request.DurationMinutes, request.Capacity, request.Confirmed), ct);
        return r.Ok ? TypedResults.Created($"/api/v1/sessions/{r.Value!.Id}", r.Value) : Problem(r);
    }

    private static async Task<IResult> Get(Guid sessionId, HttpContext ctx, UserManager<User> users, SessionService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.GetAsync(userId, sessionId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r);
    }

    private static async Task<IResult> Change(Guid sessionId, ChangeSessionRequest request, HttpContext ctx, UserManager<User> users, SessionService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.ChangeAsync(userId, sessionId, new SessionChange(
            request.Title, request.Description, request.StartsAt, request.DurationMinutes, request.Capacity, request.Confirmed), ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r);
    }

    private static async Task<IResult> Cancel(Guid sessionId, HttpContext ctx, UserManager<User> users, SessionService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.CancelAsync(userId, sessionId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r);
    }

    // POST: a place, or the waitlist when it's full (the response's myStatus and waitlistPosition say which).
    private static async Task<IResult> Register(Guid sessionId, HttpContext ctx, UserManager<User> users, SessionService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.RegisterAsync(userId, sessionId, ct);
        return r.Ok ? TypedResults.Ok(r.Value) : Problem(r);
    }

    private static async Task<IResult> Leave(Guid sessionId, HttpContext ctx, UserManager<User> users, SessionService service, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var error = await service.LeaveAsync(userId, sessionId, ct);
        return error is null ? TypedResults.NoContent() : Problem(new SessionResult<bool>(false, error));
    }

    private static async Task<IResult> Community(Guid communityId, HttpContext ctx, UserManager<User> users, SessionService service, CancellationToken ct, string? cursor = null)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var r = await service.CommunityAsync(userId, communityId, cursor, ct);
        return r.Ok ? TypedResults.Ok(new SessionPageResponse(r.Value!.Items, r.Value.NextCursor)) : Problem(r);
    }

    public static IResult Problem<T>(SessionResult<T> r)
    {
        var error = r.Error!.Value;
        var extensions = new Dictionary<string, object?>();
        if (error == SessionError.PersonalDetailsWarning) extensions["personalDetails"] = r.Details?.Select(d => d.ToString()).ToArray() ?? [];
        return TypedResults.Problem(Detail(error), statusCode: Status(error), title: error.ToString(), extensions: extensions);
    }

    public static int Status(SessionError e) => e switch
    {
        SessionError.NotAHost or SessionError.NotHost or SessionError.NotAMember or SessionError.RemovedFromSession or SessionError.AccountSuspended
            or SessionError.EmailUnverified or SessionError.HouseRulesNotAccepted => StatusCodes.Status403Forbidden,
        SessionError.SessionNotFound or SessionError.CommunityNotFound => StatusCodes.Status404NotFound,
        SessionError.CapacityBelowRegistered or SessionError.SessionCancelled or SessionError.SessionStarted
            or SessionError.SessionEnded => StatusCodes.Status409Conflict,
        SessionError.ContentBlocked or SessionError.PersonalDetailsWarning => StatusCodes.Status422UnprocessableEntity,
        SessionError.CallServiceUnavailable => StatusCodes.Status502BadGateway,
        _ => StatusCodes.Status400BadRequest,
    };

    private static string Detail(SessionError e) => e switch
    {
        SessionError.NotAHost => "Only Mentors and Creators can host sessions.",
        SessionError.NotHost => "Only the session's host can do that.",
        SessionError.NotAMember => "Join this community to see its sessions.",
        SessionError.SessionNotFound => "This session isn't available.",
        SessionError.CommunityNotFound => "This community isn't available.",
        SessionError.TitleEmpty => "Give the session a title.",
        SessionError.TitleTooLong => $"Titles can be up to {LiveSession.MaxTitleLength} characters.",
        SessionError.DescriptionTooLong => $"Descriptions can be up to {LiveSession.MaxDescriptionLength} characters.",
        SessionError.StartTooSoon => "Sessions must start at least 30 minutes from now.",
        SessionError.StartTooFar => "Sessions can start at most 90 days from now.",
        SessionError.DurationInvalid => $"Sessions last {LiveSession.MinDurationMinutes} to {LiveSession.MaxDurationMinutes} minutes.",
        SessionError.CapacityInvalid => $"Sessions have {LiveSession.MinCapacity} to {LiveSession.MaxCapacity} places.",
        SessionError.CapacityBelowRegistered => "More people are registered than that. The number of places can't go below them.",
        SessionError.SessionCancelled => "This session was cancelled.",
        SessionError.SessionStarted => "This session has started, so it can't be changed.",
        SessionError.SessionEnded => "This session has ended.",
        SessionError.NothingToChange => "Nothing was changed.",
        SessionError.ContentBlocked => "This contains words that aren't allowed in The Village.",
        SessionError.PersonalDetailsWarning => "This looks like it contains personal details. Send it again to confirm.",
        SessionError.AccountSuspended => "Your account is suspended.",
        SessionError.EmailUnverified => "Verify your email address first.",
        SessionError.HouseRulesNotAccepted => "Accept the house rules first.",
        SessionError.CannotRegisterOwn => "You're hosting this session.",
        SessionError.RemovedFromSession => "The host removed you from this session.",
        SessionError.CallServiceUnavailable => "The call service isn't available right now. Try again in a minute.",
        _ => "That isn't valid.",
    };
}
