using Api.Accounts;
using Api.Auth;
using Api.Data;
using Api.Data.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Endpoints;

public static class UserEndpoints
{
    public static RouteGroupBuilder MapUserEndpoints(this RouteGroupBuilder api)
    {
        var me = api.MapGroup("/users/me").WithTags("Users").RequireAuthorization();
        me.MapGet("", GetMe);
        me.MapPut("", UpdateMe);
        me.MapDelete("", DeleteMe).RequireRateLimiting(RateLimitSettings.Login);
        me.MapGet("/export", Export).RequireRateLimiting(RateLimitSettings.Export);
        return api;
    }

    public record DeleteAccountRequest(string? Password);

    // GET /users/me/export: "Download my data" (Accounts/AccountExportService), never cached.
    private static async Task<IResult> Export(HttpContext ctx, UserManager<User> users, AccountExportService export, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId) || await export.ExportAsync(userId, ct) is not { } data)
            return TypedResults.Unauthorized();
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers.ContentDisposition = "attachment; filename=\"the-village-my-data.json\"";
        return TypedResults.Ok(data);
    }

    // DELETE /users/me { password }: deletes the account at once (Accounts/AccountDeletionService) and
    // signs this browser out; other sign-ins end at their next check (cookies within a minute, refresh
    // tokens at once, access tokens when they expire).
    private static async Task<IResult> DeleteMe(
        [FromBody] DeleteAccountRequest? req, HttpContext ctx, UserManager<User> users, AccountDeletionService deletion, CancellationToken ct)
    {
        if (!Guid.TryParse(users.GetUserId(ctx.User), out var userId)) return TypedResults.Unauthorized();
        if (await deletion.DeleteAsync(userId, req?.Password, ct) is { } error)
        {
            var (status, detail) = error switch
            {
                DeletionError.PasswordIncorrect => (StatusCodes.Status400BadRequest, "That password isn't right."),
                DeletionError.LockedOut => (StatusCodes.Status429TooManyRequests, "Too many wrong passwords. Try again later."),
                DeletionError.AdminListed => (StatusCodes.Status409Conflict,
                    "Admin accounts can't be deleted here. Ask the owner to take your email off the Admin list first."),
                DeletionError.StorageUnavailable => (StatusCodes.Status503ServiceUnavailable,
                    "We couldn't remove your pictures just now, so your account hasn't been deleted. Try again later."),
                DeletionError.SystemAccount => (StatusCodes.Status403Forbidden, "This account can't be deleted."),
                _ => (StatusCodes.Status401Unauthorized, "Sign in again."),
            };
            return TypedResults.Problem(detail, statusCode: status, title: error.ToString());
        }
        await ctx.SignOutAsync(IdentityConstants.ApplicationScheme);
        return TypedResults.NoContent();
    }

    // GET /users/me: the signed-in user with profile, roles and pending role requests.
    private static async Task<IResult> GetMe(HttpContext ctx, UserManager<User> users, AppDbContext db)
    {
        if (await users.GetUserAsync(ctx.User) is not { } user) return TypedResults.Unauthorized();
        return TypedResults.Ok(await BuildMe(user, users, db));
    }

    // PUT /users/me: profile setup and later edits. First name, last name and display name are required.
    private static async Task<IResult> UpdateMe(
        UpdateProfileRequest req, HttpContext ctx, UserManager<User> users, AppDbContext db)
    {
        if (await users.GetUserAsync(ctx.User) is not { } user) return TypedResults.Unauthorized();

        var errors = new Dictionary<string, string[]>();
        var first = Required(req.FirstName, "firstName", 100, errors);
        var last = Required(req.LastName, "lastName", 100, errors);
        var display = Required(req.DisplayName, "displayName", 100, errors);
        var phone = Optional(req.Phone, "phone", 32, errors);
        var bio = Optional(req.Bio, "bio", 500, errors);
        if (errors.Count > 0) return TypedResults.ValidationProblem(errors);

        var profile = await db.Profiles.SingleAsync(p => p.UserId == user.Id);
        var now = DateTimeOffset.UtcNow;
        profile.FirstName = first;
        profile.LastName = last;
        profile.DisplayName = display;
        profile.Phone = phone;
        profile.Bio = bio;
        profile.ProfileCompletedAt ??= now;
        profile.UpdatedAt = now;
        await db.SaveChangesAsync();

        return TypedResults.Ok(await BuildMe(user, users, db));
    }

    internal static async Task<MeResponse> BuildMe(User user, UserManager<User> users, AppDbContext db)
    {
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == user.Id);
        var roles = await users.GetRolesAsync(user);
        var pending = await db.RoleRequests
            .Where(r => r.UserId == user.Id && r.Status == RoleRequestStatus.Pending)
            .Select(r => r.Role.Name!)
            .ToListAsync();
        // A Mentor application being considered counts as a pending Mentor role.
        if (await db.MentorApplications.AnyAsync(a => a.UserId == user.Id
                && (a.Status == MentorApplicationStatus.Submitted || a.Status == MentorApplicationStatus.InReview))
            && !pending.Contains(Role.Mentor))
            pending.Add(Role.Mentor);

        return new MeResponse(
            user.Id, user.Email!, user.Status.ToString().ToLowerInvariant(), user.EmailConfirmed,
            roles.Order().ToList(), pending,
            profile?.ProfileCompletedAt is not null,
            profile is null ? null : new ProfileResponse(
                profile.FirstName, profile.LastName, profile.DisplayName, profile.DateOfBirth,
                profile.Phone, profile.AvatarUrl, profile.Bio, profile.ProfileCompletedAt),
            MustVerifyEmail: users.Options.SignIn.RequireConfirmedEmail && !user.EmailConfirmed);
    }

    private static string? Required(string? value, string field, int max, Dictionary<string, string[]> errors)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) errors[field] = ["Required."];
        else if (v.Length > max) errors[field] = [$"Must be {max} characters or fewer."];
        return v;
    }

    private static string? Optional(string? value, string field, int max, Dictionary<string, string[]> errors)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        if (v.Length > max) errors[field] = [$"Must be {max} characters or fewer."];
        return v;
    }
}
