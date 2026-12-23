using System.Globalization;
using System.Security.Claims;
using Api.Data.Entities;

namespace Api.Auth;

// How long a sign-in lasts. Parents and Specialists stay signed in for LongSessionDays from the moment
// they signed in with their password (absolute: using the app does not extend it); anyone who also holds
// Admin or Moderator, and everyone else, keeps the shorter sliding session (CookieDays / RefreshTokenDays).
// Pure: unit-tested in SessionLifetimeTests.
public static class SessionLifetime
{
    // Unix seconds of the password sign-in, carried from token to token by /auth/refresh.
    public const string SignedInClaim = "village:signed_in";

    // Cookie property holding a long session's end (Unix seconds), set at sign-in.
    public const string EndsItem = "village.ends";

    public static DateTimeOffset? Ends(Microsoft.AspNetCore.Authentication.AuthenticationProperties props) =>
        props.Items.TryGetValue(EndsItem, out var v) &&
        long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? DateTimeOffset.FromUnixTimeSeconds(s) : null;

    private static readonly string[] LongRoles = [Role.Parent, Role.Specialist];
    private static readonly string[] ShortRoles = [Role.Admin, Role.Moderator];

    public static bool IsLong(IEnumerable<string> roles)
    {
        var list = roles.ToList();
        return list.Any(LongRoles.Contains) && !list.Any(ShortRoles.Contains);
    }

    public static bool IsLong(ClaimsPrincipal principal) =>
        IsLong(principal.FindAll(ClaimTypes.Role).Select(c => c.Value));

    // The refresh token lifetime the bearer handler stamps on every token: long enough for either rule,
    // which RefreshAllowed then narrows.
    public static TimeSpan RefreshTokenSpan(AuthSettings s) => TimeSpan.FromDays(Math.Max(s.RefreshTokenDays, s.LongSessionDays));

    public static DateTimeOffset? SignedInAt(ClaimsPrincipal principal) =>
        long.TryParse(principal.FindFirst(SignedInClaim)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var s)
            ? DateTimeOffset.FromUnixTimeSeconds(s) : null;

    public static Claim SignedInClaimFor(DateTimeOffset at) =>
        new(SignedInClaim, at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

    // A refresh token is good when it hasn't expired and, for a long session, the password sign-in was
    // under LongSessionDays ago; for a short one, the token was issued under RefreshTokenDays ago (each
    // refresh issues a new one, so short sessions slide). Tokens without the claim use the short rule.
    public static bool RefreshAllowed(
        DateTimeOffset now, DateTimeOffset tokenExpires, DateTimeOffset? signedInAt, bool isLong, AuthSettings s)
    {
        if (now >= tokenExpires) return false;
        if (isLong && signedInAt is { } at) return now < at.AddDays(s.LongSessionDays);
        var issued = tokenExpires - RefreshTokenSpan(s);
        return now < issued.AddDays(s.RefreshTokenDays);
    }
}
