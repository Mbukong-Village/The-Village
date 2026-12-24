using System.Security.Claims;
using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Api.Auth;

// Adds the sign-in time to every principal Identity builds. /auth/refresh puts the original time back,
// so for bearer tokens it is the time of the password sign-in.
public class VillageClaimsFactory(
    UserManager<User> users, RoleManager<Role> roles, IOptions<IdentityOptions> options, TimeProvider clock)
    : UserClaimsPrincipalFactory<User, Role>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(User user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(SessionLifetime.SignedInClaimFor(clock.GetUtcNow()));
        return identity;
    }
}
