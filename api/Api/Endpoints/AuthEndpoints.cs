using System.Text;
using Api.Accounts;
using Api.Auth;
using Api.Data;
using Api.Data.Entities;
using Api.Posting;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Endpoints;

public static class AuthEndpoints
{
    public const int MinimumAge = 10;

    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");

        auth.MapPost("/register", Register).RequireRateLimiting(RateLimitSettings.Register);
        auth.MapPost("/verify-email", VerifyEmail);
        auth.MapPost("/login", Login).RequireRateLimiting(RateLimitSettings.Login);
        auth.MapPost("/refresh", Refresh);
        auth.MapPost("/logout", Logout).RequireAuthorization();
        auth.MapPost("/forgot-password", ForgotPassword).RequireRateLimiting(RateLimitSettings.ForgotPassword);
        auth.MapPost("/reset-password", ResetPassword);

        return api;
    }

    // POST /auth/register: create the account, grant Parent or file a role request. With
    // Auth:RequireEmailVerification off the account is active at once and no link is sent, except to
    // emails on the Admin list, which must still verify before they get Admin.
    private static async Task<IResult> Register(
        RegisterRequest req, UserManager<User> users, AppDbContext db,
        IEmailSender<User> email, IOptions<AppSettings> app, IOptions<AuthSettings> auth, AdminRoster admins)
    {
        var mustVerify = auth.Value.RequireEmailVerification || admins.IsListed(req.Email ?? "");
        var errors = new Dictionary<string, string[]>();
        var roleName = Role.SelfSelectable.FirstOrDefault(r => string.Equals(r, req.Role, StringComparison.OrdinalIgnoreCase));
        if (roleName is null)
            errors["role"] = [$"Role must be one of: {string.Join(", ", Role.SelfSelectable)}."];

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (req.DateOfBirth == default || req.DateOfBirth > today)
            errors["dateOfBirth"] = ["A valid date of birth is required."];
        else if (AgeOn(req.DateOfBirth, today) < MinimumAge)
            errors["dateOfBirth"] = [$"Children under {MinimumAge} can't register. A parent must add them to their account."];

        if (errors.Count > 0) return TypedResults.ValidationProblem(errors);

        var now = DateTimeOffset.UtcNow;
        var user = new User
        {
            UserName = req.Email,
            Email = req.Email,
            Status = mustVerify ? UserStatus.Pending : UserStatus.Active,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var tx = await db.Database.BeginTransactionAsync();

        var created = await users.CreateAsync(user, req.Password);
        if (!created.Succeeded) return IdentityProblem(created);

        db.Profiles.Add(new Profile { UserId = user.Id, DateOfBirth = req.DateOfBirth, CreatedAt = now, UpdatedAt = now });

        var role = await db.Roles.SingleAsync(r => r.Name == roleName);
        // Parent is granted at once. Specialist waits for an Admin in role_requests. Mentor gets nothing yet:
        // the person applies (Mentor applications, SPEC.md Sprint 7), which replaced role_requests for Mentors.
        if (roleName == Role.Parent)
            db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, GrantedAt = now });
        else if (roleName != Role.Mentor)
            db.RoleRequests.Add(new RoleRequest { UserId = user.Id, RoleId = role.Id, CreatedAt = now });

        await db.SaveChangesAsync();
        await tx.CommitAsync();

        if (!mustVerify)
            return TypedResults.Created("/api/v1/users/me", new { user.Id, status = "active" });

        var token = Encode(await users.GenerateEmailConfirmationTokenAsync(user));
        var link = $"{app.Value.WebBaseUrl}/verify-email?userId={user.Id}&token={token}";
        await email.SendConfirmationLinkAsync(user, user.Email!, link);

        return TypedResults.Created("/api/v1/users/me", new { user.Id, status = "pending_verification" });
    }

    // POST /auth/verify-email: confirm the email and activate the account.
    private static async Task<IResult> VerifyEmail(VerifyEmailRequest req, UserManager<User> users, AdminRoster admins)
    {
        var user = await users.FindByIdAsync(req.UserId.ToString());
        if (user is null || Decode(req.Token) is not { } token) return InvalidLink();
        if (user.EmailConfirmed) return TypedResults.Ok();

        var result = await users.ConfirmEmailAsync(user, token);
        if (!result.Succeeded) return InvalidLink();

        user.Status = UserStatus.Active;
        user.EmailVerifiedAt = user.UpdatedAt = DateTimeOffset.UtcNow;
        await users.UpdateAsync(user);
        await admins.GrantIfListedAsync(user);
        return TypedResults.Ok();
    }

    // POST /auth/login?useCookies=true sets the session cookie (web); otherwise returns bearer + refresh tokens (mobile).
    private static async Task<IResult> Login(
        LoginRequest req, bool? useCookies, SignInManager<User> signIn, UserManager<User> users)
    {
        var cookies = useCookies == true;
        signIn.AuthenticationScheme = cookies ? IdentityConstants.ApplicationScheme : IdentityConstants.BearerScheme;

        var result = await signIn.PasswordSignInAsync(req.Email, req.Password, isPersistent: cookies, lockoutOnFailure: true);
        if (result.IsLockedOut)
            return TypedResults.Problem("Account locked. Try again later.", statusCode: StatusCodes.Status401Unauthorized, title: "locked_out");
        if (result.IsNotAllowed)
            return TypedResults.Problem("Verify your email before logging in.", statusCode: StatusCodes.Status401Unauthorized, title: "email_not_verified");
        if (!result.Succeeded)
            return TypedResults.Problem("Email or password is incorrect.", statusCode: StatusCodes.Status401Unauthorized, title: "invalid_credentials");

        if (await users.FindByEmailAsync(req.Email) is { } user)
        {
            user.LastLoginAt = DateTimeOffset.UtcNow;
            // Accounts created while verification was required can log in once it's off: activate them.
            if (user.Status == UserStatus.Pending) user.Status = UserStatus.Active;
            await users.UpdateAsync(user);
        }

        // The sign-in above already wrote the cookie or the token response.
        return TypedResults.Empty;
    }

    // POST /auth/refresh: swap a refresh token for new tokens (mobile).
    private static async Task<IResult> Refresh(
        RefreshRequest req, SignInManager<User> signIn, UserManager<User> users,
        IOptionsMonitor<BearerTokenOptions> bearerOptions, IOptions<AuthSettings> auth, TimeProvider clock)
    {
        var protector = bearerOptions.Get(IdentityConstants.BearerScheme).RefreshTokenProtector;
        var ticket = protector.Unprotect(req.RefreshToken);

        if (ticket?.Properties.ExpiresUtc is not { } expires ||
            await signIn.ValidateSecurityStampAsync(ticket.Principal) is not { } user ||
            await users.IsLockedOutAsync(user))
        {
            return TypedResults.Challenge();
        }

        // Roles are read now, so a Parent made Moderator drops to the short rule at the next refresh.
        var principal = await signIn.CreateUserPrincipalAsync(user);
        var signedInAt = SessionLifetime.SignedInAt(ticket.Principal);
        if (!SessionLifetime.RefreshAllowed(clock.GetUtcNow(), expires, signedInAt, SessionLifetime.IsLong(principal), auth.Value))
            return TypedResults.Challenge();

        // Keep the password sign-in time, so refreshing never extends a long session.
        if (signedInAt is { } at && principal.Identity is System.Security.Claims.ClaimsIdentity identity)
        {
            identity.RemoveClaim(identity.FindFirst(SessionLifetime.SignedInClaim));
            identity.AddClaim(SessionLifetime.SignedInClaimFor(at));
        }
        return TypedResults.SignIn(principal, authenticationScheme: IdentityConstants.BearerScheme);
    }

    // POST /auth/logout: web clears the cookie; mobile invalidates refresh tokens on all the user's devices.
    private static async Task<IResult> Logout(HttpContext ctx, SignInManager<User> signIn, UserManager<User> users)
    {
        var bearer = ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
        if (bearer)
        {
            if (await users.GetUserAsync(ctx.User) is { } user)
                await users.UpdateSecurityStampAsync(user);
        }
        else
        {
            await signIn.SignOutAsync();
        }
        return TypedResults.NoContent();
    }

    // POST /auth/forgot-password: same answer whether or not the account exists.
    private static async Task<IResult> ForgotPassword(
        ForgotPasswordRequest req, UserManager<User> users, IEmailSender<User> email, IOptions<AppSettings> app,
        IOptions<AuthSettings> auth)
    {
        var user = await users.FindByEmailAsync(req.Email);
        if (user is not null && await CanResetAsync(user, users, auth.Value))
            await SendResetLinkAsync(user, users, email, app.Value);
        return TypedResults.Ok(new { message = "If that account exists, a reset link has been sent." });
    }

    // Who a reset link may go to: not the system accounts, and with verification on, only confirmed emails.
    internal static async Task<bool> CanResetAsync(User user, UserManager<User> users, AuthSettings auth) =>
        user.Id != TeamAccount.Id && user.Id != FormerMember.Id
        && (!auth.RequireEmailVerification || await users.IsEmailConfirmedAsync(user));

    // Emails the person a link to /reset-password (also used by an Admin's POST /users/{id}/password-reset).
    internal static async Task SendResetLinkAsync(User user, UserManager<User> users, IEmailSender<User> email, AppSettings app)
    {
        var token = Encode(await users.GeneratePasswordResetTokenAsync(user));
        var link = $"{app.WebBaseUrl}/reset-password?email={Uri.EscapeDataString(user.Email!)}&token={token}";
        await email.SendPasswordResetLinkAsync(user, user.Email!, link);
    }

    // POST /auth/reset-password: set a new password; changing the security stamp ends existing sessions.
    private static async Task<IResult> ResetPassword(ResetPasswordRequest req, UserManager<User> users)
    {
        var user = await users.FindByEmailAsync(req.Email);
        if (user is null || Decode(req.Token) is not { } token) return InvalidLink();

        var result = await users.ResetPasswordAsync(user, token, req.NewPassword);
        if (!result.Succeeded)
        {
            return result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken))
                ? InvalidLink()
                : IdentityProblem(result);
        }

        await users.ResetAccessFailedCountAsync(user);
        return TypedResults.Ok();
    }

    private static int AgeOn(DateOnly dob, DateOnly today)
    {
        var age = today.Year - dob.Year;
        return dob > today.AddYears(-age) ? age - 1 : age;
    }

    private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    private static string? Decode(string token)
    {
        try { return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token)); }
        catch (FormatException) { return null; }
    }

    private static ProblemHttpResult InvalidLink() =>
        TypedResults.Problem("This link is invalid or has expired.", statusCode: StatusCodes.Status400BadRequest, title: "invalid_link");

    private static ValidationProblem IdentityProblem(IdentityResult result) =>
        TypedResults.ValidationProblem(result.Errors
            .GroupBy(e => e.Code)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));
}
