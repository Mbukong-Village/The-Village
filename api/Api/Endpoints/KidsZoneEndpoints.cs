using System.Globalization;
using Api.Auth;
using Api.Data.Entities;
using Api.KidsZone;
using Microsoft.AspNetCore.Identity;

namespace Api.Endpoints;

// Kids Zone (SPEC.md Sprint 10), Parents only. Detail text is fixed per error code and never holds a PIN.
public static class KidsZoneEndpoints
{
    public record SetPinRequest(string? Pin, string? Password);

    public static RouteGroupBuilder MapKidsZoneEndpoints(this RouteGroupBuilder api)
    {
        var kids = api.MapGroup("/kids-zone").WithTags("Kids Zone").RequireAuthorization(Policies.ParentOnly);
        kids.MapGet("/pin", GetPin);
        // Needs the account password, so it is rate limited per user.
        kids.MapPut("/pin", SetPin).RequireRateLimiting(RateLimitSettings.PinSet);
        return api;
    }

    private static async Task<IResult> GetPin(HttpContext ctx, UserManager<User> users, KidsZonePinService pins, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        return TypedResults.Ok(await pins.StatusAsync(userId, ct));
    }

    private static async Task<IResult> SetPin(SetPinRequest request, HttpContext ctx, UserManager<User> users, KidsZonePinService pins, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        var error = await pins.SetAsync(userId, request.Pin, request.Password, ct);
        return error is null ? TypedResults.NoContent() : Problem(ctx, new PinCheck(error));
    }

    // Also used by the PIN-checking endpoints (leaving, more time): adds triesLeft or lockedUntil and Retry-After.
    public static IResult Problem(HttpContext ctx, PinCheck check)
    {
        var error = check.Error!.Value;
        var extensions = new Dictionary<string, object?>();
        if (check.TriesLeft is { } left) extensions["triesLeft"] = left;
        if (check.LockedUntil is { } until)
        {
            extensions["lockedUntil"] = until;
            var seconds = Math.Max(1, (int)Math.Ceiling((until - ctx.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow()).TotalSeconds));
            ctx.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        }
        return TypedResults.Problem(Detail(error), statusCode: Status(error), title: error.ToString(), extensions: extensions);
    }

    public static int Status(KidsZoneError e) => e switch
    {
        KidsZoneError.PinNotSet => StatusCodes.Status409Conflict,
        KidsZoneError.PinLocked => StatusCodes.Status429TooManyRequests,
        _ => StatusCodes.Status400BadRequest,
    };

    private static string Detail(KidsZoneError e) => e switch
    {
        KidsZoneError.PinInvalid => $"A PIN is {KidsZoneRules.MinPinLength} to {KidsZoneRules.MaxPinLength} digits.",
        KidsZoneError.PinTooEasy => "That PIN is too easy to guess. Avoid repeated digits and runs like 1234.",
        KidsZoneError.PinIncorrect => "That PIN isn't right.",
        KidsZoneError.PasswordIncorrect => "That password isn't right.",
        KidsZoneError.PinNotSet => "Set a Kids Zone PIN first.",
        KidsZoneError.PinLocked => "Too many wrong PINs. Try again in a few minutes.",
        _ => "That isn't valid.",
    };
}
