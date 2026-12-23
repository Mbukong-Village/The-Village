using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Api.Auth;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

// Parents and Specialists stay signed in 21 days from the password sign-in; others keep 14 sliding days.
public class SessionLifetimeRuleTests
{
    private static readonly AuthSettings S = new();
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(new[] { "Parent" }, true)]
    [InlineData(new[] { "Specialist" }, true)]
    [InlineData(new[] { "Parent", "Mentor" }, true)]
    [InlineData(new[] { "Parent", "Admin" }, false)]
    [InlineData(new[] { "Specialist", "Moderator" }, false)]
    [InlineData(new[] { "Mentor" }, false)]
    [InlineData(new string[0], false)]
    public void IsLong(string[] roles, bool expected) => Assert.Equal(expected, SessionLifetime.IsLong(roles));

    [Fact]
    public void RefreshTokensLastLongEnoughForEitherRule() =>
        Assert.Equal(TimeSpan.FromDays(21), SessionLifetime.RefreshTokenSpan(S));

    [Theory]
    [InlineData(20.9, true)]
    [InlineData(21, false)]
    public void LongSession_CountsFromThePasswordSignIn(double days, bool allowed)
    {
        // The token was refreshed yesterday, so it would last 20 more days; the sign-in still decides.
        var now = T0.AddDays(days);
        var expires = now.AddDays(20);
        Assert.Equal(allowed, SessionLifetime.RefreshAllowed(now, expires, T0, isLong: true, S));
    }

    [Theory]
    [InlineData(13.9, true)]
    [InlineData(14, false)]
    public void ShortSession_CountsFromTheLastRefresh(double days, bool allowed)
    {
        var expires = T0 + SessionLifetime.RefreshTokenSpan(S);
        Assert.Equal(allowed, SessionLifetime.RefreshAllowed(T0.AddDays(days), expires, T0, isLong: false, S));
    }

    [Fact]
    public void ExpiredTokens_AreRefused() =>
        Assert.False(SessionLifetime.RefreshAllowed(T0.AddDays(2), T0.AddDays(1), T0, isLong: true, S));

    [Fact]
    public void TokensWithoutTheSignInTime_UseTheShortRule()
    {
        var expires = T0 + SessionLifetime.RefreshTokenSpan(S);
        Assert.False(SessionLifetime.RefreshAllowed(T0.AddDays(15), expires, null, isLong: true, S));
    }

    [Fact]
    public void SignInClaim_RoundTrips()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([SessionLifetime.SignedInClaimFor(T0)]));
        Assert.Equal(T0, SessionLifetime.SignedInAt(principal));
    }
}

[Collection("api")]
public class SessionLifetimeTests(ApiFactory factory)
{
    private (WebApplicationFactory<Program> App, FakeClock Clock) WithClock()
    {
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
        }));
        return (app, clock);
    }

    private static HttpClient Client(WebApplicationFactory<Program> app) =>
        app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });

    private static async Task<TokenResponse> BearerLoginAsync(HttpClient client, string email)
    {
        var res = await client.LoginAsync(email);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string token) =>
        client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = token });

    private static DateTimeOffset CookieExpires(HttpResponseMessage login)
    {
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("village.auth="));
        var part = cookie.Split(';').Select(p => p.Trim()).Single(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase));
        return DateTimeOffset.Parse(part["expires=".Length..], System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task ParentCookie_Lasts21Days_AndIsNotRenewed()
    {
        var email = await factory.CreateUserAsync("Parent");
        var client = factory.CreateApiClient();
        var before = DateTimeOffset.UtcNow;
        var login = await client.LoginAsync(email, cookies: true);

        var expires = CookieExpires(login);
        Assert.InRange(expires, before.AddDays(21).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(21).AddMinutes(1));
        var me = await client.GetAsync("/api/v1/users/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.False(me.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task AdminCookie_KeepsThe14DaySession()
    {
        var client = factory.CreateApiClient();
        var before = DateTimeOffset.UtcNow;
        var login = await client.LoginAsync(await factory.AdminEmailAsync(), cookies: true);

        Assert.InRange(CookieExpires(login), before.AddDays(14).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(14).AddMinutes(1));
    }

    [Fact]
    public async Task ParentCookie_StillWorksOnDay20_AndEndsAfterDay21()
    {
        var email = await factory.CreateUserAsync("Parent");
        var (app, clock) = WithClock();
        await using var _ = app;
        var client = Client(app);
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();

        clock.Advance(TimeSpan.FromDays(20));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/users/me")).StatusCode);
        clock.Advance(TimeSpan.FromDays(1.1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/users/me")).StatusCode);
    }

    [Fact]
    public async Task ParentRefresh_WorksOnDay20_ButNotAfterDay21_EvenAfterRefreshing()
    {
        var email = await factory.CreateUserAsync("Parent");
        var (app, clock) = WithClock();
        await using var _ = app;
        var client = Client(app);
        var tokens = await BearerLoginAsync(client, email);

        clock.Advance(TimeSpan.FromDays(20));
        var day20 = await RefreshAsync(client, tokens.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, day20.StatusCode);
        var newer = (await day20.Content.ReadFromJsonAsync<TokenResponse>())!;

        clock.Advance(TimeSpan.FromDays(1.1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, newer.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task AdminRefresh_EndsAfter14DaysWithoutUse()
    {
        var (app, clock) = WithClock();
        await using var _ = app;
        var client = Client(app);
        var tokens = await BearerLoginAsync(client, await factory.AdminEmailAsync());

        clock.Advance(TimeSpan.FromDays(13));
        var day13 = await RefreshAsync(client, tokens.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, day13.StatusCode);
        var newer = (await day13.Content.ReadFromJsonAsync<TokenResponse>())!;

        // Sliding: the day-13 token is good for 14 days from day 13.
        clock.Advance(TimeSpan.FromDays(13));
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, newer.RefreshToken)).StatusCode);
        clock.Advance(TimeSpan.FromDays(1.1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, newer.RefreshToken)).StatusCode);
    }
}
