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

    private readonly TestPosting t = new(factory);

    // A new Parent who has never verified, signed in, in a Topic community, with the house rules accepted.
    private async Task<(HttpClient Client, Guid Community)> UnverifiedParentInAGroupAsync(WebApplicationFactory<Program> app)
    {
        var client = Client(app);
        var email = TestApi.NewEmail();
        (await client.RegisterAsync(email)).EnsureSuccessStatusCode();
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        var community = await t.TopicAsync();
        await t.JoinAsync(await t.IdOfAsync(email), community);
        var rules = await (await client.GetAsync("/api/v1/house-rules")).JsonAsync();
        (await client.PostAsJsonAsync("/api/v1/house-rules/accept", new { version = rules.GetProperty("version").GetInt32() })).EnsureSuccessStatusCode();
        return (client, community);
    }

    [Fact]
    public async Task AnUnverifiedParent_PostsAndComments_InTheirGroup()
    {
        await using var app = Open();
        var (client, community) = await UnverifiedParentInAGroupAsync(app);

        var me = await (await client.GetAsync("/api/v1/users/me")).JsonAsync();
        Assert.False(me.GetProperty("emailVerified").GetBoolean());
        Assert.False(me.GetProperty("mustVerifyEmail").GetBoolean());

        var post = await client.PostAsJsonAsync($"/api/v1/communities/{community}/posts", new { body = "Any tips for the 6-month sleep change?" });
        Assert.Equal(HttpStatusCode.Created, post.StatusCode);
        var view = await post.JsonAsync();
        var comment = await client.PostAsJsonAsync($"/api/v1/posts/{view.GetProperty("id").GetGuid()}/comments", new { body = "Following!" });
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);
    }

    [Fact]
    public async Task HouseRules_AreReadAndAccepted_AndAnOldVersionIsRefused()
    {
        var client = await factory.CookieClientAsync(await factory.CreateUserAsync());
        var rules = await (await client.GetAsync("/api/v1/house-rules")).JsonAsync();
        var version = rules.GetProperty("version").GetInt32();
        Assert.False(string.IsNullOrEmpty(rules.GetProperty("text").GetString()));

        var stale = await client.PostAsJsonAsync("/api/v1/house-rules/accept", new { version = version + 1 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("HouseRulesOutdated", (await stale.JsonAsync()).GetProperty("title").GetString());

        var ok = await client.PostAsJsonAsync("/api/v1/house-rules/accept", new { version });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.True((await ok.JsonAsync()).GetProperty("acceptedByMe").GetBoolean());
        Assert.True((await (await client.GetAsync("/api/v1/house-rules")).JsonAsync()).GetProperty("acceptedByMe").GetBoolean());
    }

    [Fact]
    public async Task PostsPublishAtOnce_ByDefault()
    {
        Assert.False(new Api.Posting.PostingSettings().ReviewAllPosts);
        var appsettings = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));
        Assert.False(appsettings.RootElement.GetProperty("Posting").GetProperty("ReviewAllPosts").GetBoolean());
    }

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
