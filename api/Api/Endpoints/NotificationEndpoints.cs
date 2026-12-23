using Api.Auth;
using Api.Data.Entities;
using Api.Notifications;
using Microsoft.AspNetCore.Identity;

namespace Api.Endpoints;

// The signed-in person's notifications: newest first with the unread count, and "mark read".
public static class NotificationEndpoints
{
    public static RouteGroupBuilder MapNotificationEndpoints(this RouteGroupBuilder api)
    {
        var notes = api.MapGroup("/notifications").WithTags("Notifications").RequireAuthorization();
        notes.MapGet("", async (HttpContext ctx, UserManager<User> users, NotificationService service, CancellationToken ct) =>
            Guid.TryParse(users.GetUserId(ctx.User), out var userId) ? Results.Ok(await service.MineAsync(userId, ct)) : Results.Unauthorized());
        notes.MapPost("/{id:guid}/read", async (Guid id, HttpContext ctx, UserManager<User> users, NotificationService service, CancellationToken ct) =>
            !Guid.TryParse(users.GetUserId(ctx.User), out var userId) ? Results.Unauthorized()
            : await service.MarkReadAsync(userId, id, ct) ? Results.NoContent() : Results.NotFound());
        return api;
    }
}
