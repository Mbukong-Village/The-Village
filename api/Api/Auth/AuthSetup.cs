using System.Threading.RateLimiting;
using Api.Data;
using Api.Data.Entities;
using Api.Email;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace Api.Auth;

public static class AuthSetup
{
    public static IServiceCollection AddVillageAuth(this IServiceCollection services, IConfiguration config)
    {
        var auth = config.GetSection("Auth").Get<AuthSettings>() ?? new AuthSettings();
        var limits = config.GetSection("RateLimits").Get<RateLimitSettings>() ?? new RateLimitSettings();
        var cors = config.GetSection("Cors").Get<CorsSettings>() ?? new CorsSettings();
        services.Configure<AppSettings>(config.GetSection("App"));
        services.Configure<AuthSettings>(config.GetSection("Auth"));
        services.Configure<RateLimitSettings>(config.GetSection("RateLimits"));

        // Identity with both schemes: the application cookie (web) and bearer tokens (mobile).
        // The default scheme accepts either.
        services.AddIdentityApiEndpoints<User>(o =>
            {
                o.Password.RequiredLength = 8;
                o.Password.RequireUppercase = true;
                o.Password.RequireLowercase = true;
                o.Password.RequireDigit = true;
                o.Password.RequireNonAlphanumeric = true;

                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = auth.MaxFailedAttempts;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(auth.LockoutMinutes);

                o.User.RequireUniqueEmail = true;
                o.SignIn.RequireConfirmedEmail = auth.RequireEmailVerification;
            })
            .AddRoles<Role>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddClaimsPrincipalFactory<VillageClaimsFactory>();

        // Azure settings are checked at startup, so a missing sender fails the deploy, not the first email.
        services.AddOptions<EmailSettings>().Bind(config.GetSection("Email"))
            .Validate(e => !string.Equals(e.Provider, EmailSettings.Azure, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(e.FromAddress)
                    && (!string.IsNullOrWhiteSpace(e.ConnectionString) || e.Endpoint?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true)),
                "Email:Provider=Azure needs Email:FromAddress and Email:Endpoint (https) or Email__ConnectionString.")
            .ValidateOnStart();
        var emailProvider = config["Email:Provider"] ?? EmailSettings.Log;
        if (string.Equals(emailProvider, EmailSettings.Azure, StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IEmailSender<User>, AzureEmailSender>();
        else if (string.Equals(emailProvider, EmailSettings.Log, StringComparison.OrdinalIgnoreCase))
            services.AddTransient<IEmailSender<User>, LogEmailSender>();
        else
            throw new InvalidOperationException($"Email:Provider must be {EmailSettings.Log} or {EmailSettings.Azure}.");

        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = "village.auth";
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.ExpireTimeSpan = TimeSpan.FromDays(auth.CookieDays);
            o.SlidingExpiration = true;
            // Parents and Specialists: a fixed LongSessionDays from sign-in. The end date is kept in the
            // cookie's properties and checked on every request, because the security-stamp check renews
            // cookies (with a new expiry) and would otherwise extend it. A re-issue (RefreshSignInAsync)
            // keeps IssuedUtc, so the end date doesn't move.
            o.Events.OnSigningIn = ctx =>
            {
                if (SessionLifetime.IsLong(ctx.Principal!))
                {
                    var issued = ctx.Properties.IssuedUtc ?? DateTimeOffset.UtcNow;
                    var ends = issued.AddDays(auth.LongSessionDays);
                    ctx.Properties.ExpiresUtc = ends;
                    ctx.Properties.Items[SessionLifetime.EndsItem] = ends.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
                return Task.CompletedTask;
            };
            var checkStamp = o.Events.OnValidatePrincipal;
            o.Events.OnValidatePrincipal = async ctx =>
            {
                if (SessionLifetime.Ends(ctx.Properties) is { } ends &&
                    ctx.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow() >= ends)
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                    return;
                }
                await checkStamp(ctx);
                // A renewed cookie keeps the original end date.
                if (ctx.ShouldRenew && SessionLifetime.Ends(ctx.Properties) is { } end) ctx.Properties.ExpiresUtc = end;
            };            // An API: answer 401/403 instead of redirecting to a login page.
            o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        });

        services.Configure<BearerTokenOptions>(IdentityConstants.BearerScheme, o =>
        {
            o.BearerTokenExpiration = TimeSpan.FromMinutes(auth.AccessTokenMinutes);
            o.RefreshTokenExpiration = SessionLifetime.RefreshTokenSpan(auth);
        });

        // Re-check the security stamp often so a password reset ends cookie sessions within a minute.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.AdminOnly, p => p.RequireRole(Role.Admin))
            .AddPolicy(Policies.ParentOnly, p => p.RequireRole(Role.Parent))
            .AddPolicy(Policies.ModeratorOnly, p => p.RequireRole(Role.Moderator, Role.Admin))
            .AddPolicy(Policies.CommunityMember, p => p.RequireRole(Role.Parent, Role.Mentor, Role.Specialist, Role.Moderator, Role.Admin));
        services.AddScoped<AdminRoster>();

        // Only the web app's configured origins; credentials allowed so the cookie is sent.
        services.AddCors(o => o.AddDefaultPolicy(p => p
            .WithOrigins(cors.AllowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()));

        // Per-IP fixed windows. Behind the Azure gateway this needs forwarded headers to see the client IP.
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(RateLimitSettings.Login, ctx => PerIp(ctx, limits.LoginPerMinute, TimeSpan.FromMinutes(1)));
            o.AddPolicy(RateLimitSettings.Register, ctx => PerIp(ctx, limits.RegisterPerHour, TimeSpan.FromHours(1)));
            o.AddPolicy(RateLimitSettings.ForgotPassword, ctx => PerIp(ctx, limits.ForgotPasswordPerHour, TimeSpan.FromHours(1)));
            o.AddPolicy(RateLimitSettings.Membership, ctx => PerUser(ctx, limits.MembershipChangesPerMinute, TimeSpan.FromMinutes(1)));
            o.AddPolicy(RateLimitSettings.Likes, ctx => PerUser(ctx, limits.LikesPerHour, TimeSpan.FromHours(1)));
            o.AddPolicy(RateLimitSettings.PinSet, ctx => PerUser(ctx, limits.PinSetsPerHour, TimeSpan.FromHours(1)));
            o.AddPolicy(RateLimitSettings.Export, ctx => PerUser(ctx, limits.ExportsPerHour, TimeSpan.FromHours(1)));
            o.AddPolicy(RateLimitSettings.StaffPasswordReset, ctx => PerUser(ctx, limits.StaffPasswordResetsPerHour, TimeSpan.FromHours(1)));
        });

        return services;
    }

    // Signed-in endpoints: one bucket per user, so people sharing an IP (a family, an office) don't
    // use up each other's allowance. Falls back to the IP if there is no user.
    private static RateLimitPartition<string> PerUser(HttpContext ctx, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value is { } id
                ? $"user:{id}" : $"ip:{ctx.Connection.RemoteIpAddress}",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });

    private static RateLimitPartition<string> PerIp(HttpContext ctx, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });
}
