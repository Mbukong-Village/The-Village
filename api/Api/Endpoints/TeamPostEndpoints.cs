using Api.Auth;
using Api.Data.Entities;
using Api.Posting;
using Microsoft.AspNetCore.Identity;

namespace Api.Endpoints;

// Community Team posts (SPEC.md Sprint 4): Admins only. Published at once as "Community Team";
// the audit log records which Admin wrote each one.
public static class TeamPostEndpoints
{
    public record TeamPostRequest(string? Body);

    public static RouteGroupBuilder MapTeamPostEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/admin/communities/{communityId:guid}/team-posts", Publish)
            .WithTags("Admin").RequireAuthorization(Policies.AdminOnly);
        return api;
    }

    // POST /admin/communities/{communityId}/team-posts { body }
    private static async Task<IResult> Publish(
        Guid communityId, TeamPostRequest request, HttpContext ctx, UserManager<User> users, PostService service,
        CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var adminId)) return TypedResults.Unauthorized();
        var r = await service.PublishTeamPostAsync(adminId, communityId, request.Body, ct);
        return r.Ok
            ? TypedResults.Created($"/api/v1/posts/{r.Value!.Id}", PostEndpoints.ToResponse(r.Value))
            : PostEndpoints.Problem(r, ctx);
    }
}
