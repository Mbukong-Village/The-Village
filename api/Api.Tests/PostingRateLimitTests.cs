using System.Net;
using System.Net.Http.Json;
using Api.Posting;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

// Per-user limits with the real numbers (5 posts and 30 comments an hour), on an app with a clock the
// test can move. Only saved posts and comments count.
[Collection("api")]
public class PostingRateLimitTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private (WebApplicationFactory<Program> App, FakeClock Clock) LimitedApp()
    {
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimits:PostsPerHour", "5");
            b.UseSetting("RateLimits:CommentsPerHour", "30");
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<TimeProvider>();
                s.AddSingleton<TimeProvider>(clock);
            });
        });
        return (app, clock);
    }

    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> app, string email)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        return client;
    }

    private record Setup(Guid Community, HttpClient Alice, HttpClient Bob, Guid AliceId);

    private async Task<Setup> SetUpAsync(WebApplicationFactory<Program> app)
    {
        var community = await t.TopicAsync();
        var (alice, aliceEmail) = await t.WriterAccountAsync();
        var (bob, bobEmail) = await t.WriterAccountAsync();
        await t.JoinAsync(alice, community);
        await t.JoinAsync(bob, community);
        return new Setup(community, await LoginAsync(app, aliceEmail), await LoginAsync(app, bobEmail), alice);
    }

    private static Task<HttpResponseMessage> Post(HttpClient c, Guid community, string body = "hello", bool confirmed = false) =>
        c.PostAsJsonAsync($"/api/v1/communities/{community}/posts", new { body, confirmed });

    [Fact]
    public async Task FivePostsAnHour_ThenA429_WithRetryAfter()
    {
        var (app, _) = LimitedApp();
        await using var _app = app;
        var (community, alice, bob, _) = await SetUpAsync(app);

        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Created, (await Post(alice, community, $"post {i}")).StatusCode);
        var sixth = await Post(alice, community, "one more");

        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        var problem = await sixth.JsonAsync();
        Assert.Equal("RateLimited", problem.GetProperty("title").GetString());
        var seconds = problem.GetProperty("retryAfterSeconds").GetInt32();
        Assert.InRange(seconds, 1, 3600);
        Assert.Equal(seconds.ToString(), sixth.Headers.RetryAfter?.Delta?.TotalSeconds.ToString());
        // Someone else isn't affected.
        Assert.Equal(HttpStatusCode.Created, (await Post(bob, community)).StatusCode);
    }

    [Fact]
    public async Task TheLimit_FreesUpAnHourLater()
    {
        var (app, clock) = LimitedApp();
        await using var _app = app;
        var (community, alice, _, _) = await SetUpAsync(app);
        for (var i = 0; i < 5; i++) await Post(alice, community, $"post {i}");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(alice, community)).StatusCode);

        clock.Advance(TimeSpan.FromMinutes(61));

        Assert.Equal(HttpStatusCode.Created, (await Post(alice, community)).StatusCode);
    }

    [Fact]
    public async Task RefusedAttempts_DoNotCount_DeletedPostsDo()
    {
        var (app, _) = LimitedApp();
        await using var _app = app;
        var (community, alice, _, _) = await SetUpAsync(app);

        // Three personal-details warnings and an empty post: refused, so not counted.
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(alice, community, "call 555-123-4567")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(alice, community, " ")).StatusCode);
        var first = await (await Post(alice, community, "call 555-123-4567", confirmed: true)).JsonAsync();
        // Deleting doesn't give a post back.
        await alice.DeleteAsync($"/api/v1/posts/{first.GetProperty("id").GetGuid()}");
        for (var i = 0; i < 4; i++) Assert.Equal(HttpStatusCode.Created, (await Post(alice, community, $"post {i}")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(alice, community)).StatusCode);
    }

    [Fact]
    public async Task ManyPostsAtOnce_StopAtTheLimit()
    {
        var (app, _) = LimitedApp();
        await using var _app = app;
        var (community, alice, _, _) = await SetUpAsync(app);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Post(alice, community, $"burst {i}")));

        Assert.Equal(5, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, results.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task ThirtyCommentsAnHour_ThenRefused()
    {
        var (app, _) = LimitedApp();
        await using var _app = app;
        var (community, _, bob, aliceId) = await SetUpAsync(app);
        var post = (await (await Post(bob, community)).JsonAsync()).GetProperty("id").GetGuid();

        // The comment endpoint comes later: comment through the service, on the same app and clock.
        using var scope = app.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<PostService>();
        for (var i = 0; i < 30; i++) Assert.True((await service.AddCommentAsync(aliceId, post, new PostInput($"c{i}"))).Ok);

        var refused = await service.AddCommentAsync(aliceId, post, new PostInput("one more"));
        Assert.Equal(PostingError.RateLimited, refused.Error);
        Assert.NotNull(refused.RetryAfter);
    }
}
