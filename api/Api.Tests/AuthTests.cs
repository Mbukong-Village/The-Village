using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;

namespace Api.Tests;

[Collection("api")]
public class AuthTests(ApiFactory factory)
{
    [Theory]
    [InlineData("short")]
    [InlineData("alllowercase1!")]
    [InlineData("NoDigitsHere!")]
    [InlineData("NoSymbols123")]
    public async Task Register_RejectsWeakPasswords(string password)
    {
        var res = await factory.CreateApiClient().RegisterAsync(TestApi.NewEmail(), password: password);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Register_RefusesChildrenUnder10()
    {
        var dob = DateTime.UtcNow.AddYears(-9).ToString("yyyy-MM-dd");

        var res = await factory.CreateApiClient().RegisterAsync(TestApi.NewEmail(), dateOfBirth: dob);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("parent", (await res.Content.ReadAsStringAsync()).ToLowerInvariant());
    }

    [Fact]
    public async Task Register_RefusesAdminAndDuplicateEmail()
    {
        var client = factory.CreateApiClient();
        var email = TestApi.NewEmail();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.RegisterAsync(TestApi.NewEmail(), role: "Admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.RegisterAsync(email)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.RegisterAsync(email)).StatusCode);
    }

    [Fact]
    public async Task Parent_IsGrantedAtOnce_SpecialistWaitsForApproval_MentorApplies()
    {
        var parent = await (await (await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"))).GetAsync("/api/v1/users/me")).JsonAsync();
        var specialist = await (await (await factory.CookieClientAsync(await factory.CreateUserAsync("Specialist"))).GetAsync("/api/v1/users/me")).JsonAsync();
        var mentor = await (await (await factory.CookieClientAsync(await factory.CreateUserAsync("Mentor"))).GetAsync("/api/v1/users/me")).JsonAsync();

        Assert.Equal(["Parent"], parent.Strings("roles"));
        Assert.Empty(specialist.Strings("roles"));
        Assert.Equal(["Specialist"], specialist.Strings("pendingRoles"));
        // Mentors apply (SPEC.md Sprint 7): no role and nothing pending until an application is sent.
        Assert.Empty(mentor.Strings("roles"));
        Assert.Empty(mentor.Strings("pendingRoles"));
    }

    [Fact]
    public async Task Login_BeforeVerification_IsRefused()
    {
        var client = factory.CreateApiClient();
        var email = TestApi.NewEmail();
        await client.RegisterAsync(email);

        var res = await client.LoginAsync(email, cookies: true);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal("email_not_verified", (await res.JsonAsync()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task CookieLogin_SetsSecureHttpOnlyCookie_AndLogoutEndsSession()
    {
        var email = await factory.CreateUserAsync();
        var client = factory.CreateApiClient();

        var login = await client.LoginAsync(email, cookies: true);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("village.auth=")).ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=lax", cookie);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/users/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/users/me")).StatusCode);
    }

    [Fact]
    public async Task BearerLogin_Refresh_AndLogoutInvalidatesRefreshToken()
    {
        var (client, tokens) = await factory.BearerClientAsync(await factory.CreateUserAsync());
        Assert.Equal(900, tokens.ExpiresIn);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/users/me")).StatusCode);

        var refreshed = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = tokens.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var newTokens = (await refreshed.Content.ReadFromJsonAsync<TokenResponse>())!;

        client.DefaultRequestHeaders.Authorization = new("Bearer", newTokens.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/auth/logout", null)).StatusCode);

        var afterLogout = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = newTokens.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Lockout_AfterFiveFailures_EvenWithRightPassword()
    {
        var email = await factory.CreateUserAsync();
        var client = factory.CreateApiClient();

        for (var i = 0; i < 5; i++) await client.LoginAsync(email, password: "Wrong!pass1");
        var res = await client.LoginAsync(email);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal("locked_out", (await res.JsonAsync()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task ForgotPassword_SameAnswerForUnknownEmail_AndResetLinkWorksOnce()
    {
        var email = await factory.CreateUserAsync();
        var client = factory.CreateApiClient();

        var known = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email });
        var unknown = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = TestApi.NewEmail() });
        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());

        var token = QueryHelpers.ParseQuery(new Uri(factory.Emails.ResetLinks[email]).Query)["token"].ToString();
        var reset = await client.PostAsJsonAsync("/api/v1/auth/reset-password", new { email, token, newPassword = "N3w!passw0rd" });
        var reused = await client.PostAsJsonAsync("/api/v1/auth/reset-password", new { email, token, newPassword = "An0ther!pass" });

        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, password: "N3w!passw0rd")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync(email)).StatusCode);
    }

    [Fact]
    public async Task ProfileSetup_RequiresNames_ThenMarksProfileComplete()
    {
        var client = await factory.CookieClientAsync(await factory.CreateUserAsync());

        var missing = await client.PutAsJsonAsync("/api/v1/users/me", new { firstName = "Ann" });
        var ok = await client.PutAsJsonAsync("/api/v1/users/me",
            new { firstName = "Ann", lastName = "Lee", displayName = "Ann L", phone = "555-0100" });

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var me = await ok.JsonAsync();
        Assert.True(me.GetProperty("profileComplete").GetBoolean());
        Assert.Equal("Ann L", me.GetProperty("profile").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Cors_AllowsOnlyTheWebApp()
    {
        var client = factory.CreateApiClient();

        var allowed = await client.SendAsync(Preflight(ApiFactory.WebOrigin));
        var refused = await client.SendAsync(Preflight("https://evil.example"));

        Assert.Equal(ApiFactory.WebOrigin, allowed.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", allowed.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.False(refused.Headers.Contains("Access-Control-Allow-Origin"));
    }

    private static HttpRequestMessage Preflight(string origin)
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/login");
        req.Headers.Add("Origin", origin);
        req.Headers.Add("Access-Control-Request-Method", "POST");
        return req;
    }
}
