using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;

namespace Api.Tests;

// Auth:RequireEmailVerification = false (the current app setting): sign-ups get straight in.
[Collection("api")]
public class OpenSignupTests(ApiFactory factory)
{
    private const string ListedAdmin = "open-admin@village.test";

    private WebApplicationFactory<Program> Open() => factory.WithWebHostBuilder(b => b
        .UseSetting("Auth:RequireEmailVerification", "false")
        .UseSetting("Admin:Emails:1", ListedAdmin));

    private static HttpClient Client(WebApplicationFactory<Program> app) =>
        app.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

    [Fact]
    public async Task Register_ThenLogin_WithoutVerification_AndNoEmailSent()
    {
        await using var app = Open();
        var client = Client(app);
        var email = TestApi.NewEmail();

        var reg = await client.RegisterAsync(email);
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);
        Assert.Equal("active", (await reg.JsonAsync()).GetProperty("status").GetString());
        Assert.False(factory.Emails.VerifyLinks.ContainsKey(email));

        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email, cookies: true)).StatusCode);
        var me = await (await client.GetAsync("/api/v1/users/me")).JsonAsync();
        Assert.Contains("Parent", me.Strings("roles"));
    }

    [Fact]
    public async Task AccountCreatedWhileVerificationWasRequired_CanLogInOnceItIsOff()
    {
        var email = TestApi.NewEmail();
        Assert.Equal(HttpStatusCode.Created, (await factory.CreateApiClient().RegisterAsync(email)).StatusCode);

        await using var app = Open();
        Assert.Equal(HttpStatusCode.OK, (await Client(app).LoginAsync(email)).StatusCode);
    }

    [Fact]
    public async Task ListedAdminEmail_StillGetsALink_AndNoAdminUntilVerified()
    {
        await using var app = Open();
        var client = Client(app);

        var reg = await client.RegisterAsync(ListedAdmin);
        Assert.Equal("pending_verification", (await reg.JsonAsync()).GetProperty("status").GetString());
        Assert.True(factory.Emails.VerifyLinks.ContainsKey(ListedAdmin));

        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(ListedAdmin, cookies: true)).StatusCode);
        var before = await (await client.GetAsync("/api/v1/users/me")).JsonAsync();
        Assert.DoesNotContain("Admin", before.Strings("roles"));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/users")).StatusCode);

        var query = QueryHelpers.ParseQuery(new Uri(factory.Emails.VerifyLinks[ListedAdmin]).Query);
        (await client.PostAsJsonAsync("/api/v1/auth/verify-email",
            new { userId = query["userId"].ToString(), token = query["token"].ToString() })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(ListedAdmin, cookies: true)).StatusCode);
        var after = await (await client.GetAsync("/api/v1/users/me")).JsonAsync();
        Assert.Contains("Admin", after.Strings("roles"));
    }

    [Fact]
    public async Task ForgotPassword_SendsAResetLink_ToUnverifiedAccounts()
    {
        await using var app = Open();
        var client = Client(app);
        var email = TestApi.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();

        await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email });

        Assert.True(factory.Emails.ResetLinks.ContainsKey(email));
    }
}
