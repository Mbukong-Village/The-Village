using System.Net;
using System.Net.Http.Json;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// The Sprint 4 comment and like endpoints (SPEC.md): /posts/{id}/comments, /comments/{id},
// /posts/{id}/like and /comments/{id}/like. The rules themselves are PostService's and EngagementService's.
[Collection("api")]
public class CommentAndLikeEndpointTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private record Member(Guid Id, HttpClient Client);

    private async Task<(Guid Community, Member Alice, Member Bob)> CommunityAsync()
    {
        var community = await t.TopicAsync();
        var alice = await t.WriterAccountAsync(displayName: "Alice");
        var bob = await t.WriterAccountAsync(displayName: "Bob");
        await t.JoinAsync(alice.Id, community);
        await t.JoinAsync(bob.Id, community);
        return (community, new Member(alice.Id, await factory.CookieClientAsync(alice.Email)), new Member(bob.Id, await factory.CookieClientAsync(bob.Email)));
    }

    private async Task<HttpClient> OutsiderAsync() => await factory.CookieClientAsync((await t.WriterAccountAsync()).Email);

    private static async Task<string?> CodeAsync(HttpResponseMessage res) => (await res.JsonAsync()).GetProperty("title").GetString();

    private static async Task<List<string?>> CommentBodiesAsync(HttpClient client, Guid post) =>
        (await (await client.GetAsync($"/api/v1/posts/{post}/comments")).JsonAsync()).GetProperty("items").EnumerateArray()
            .Select(c => c.GetProperty("body").GetString()).ToList();

    private Task BlockAsync(Guid blocker, Guid blocked) => t.Db(async db =>
    {
        db.UserBlocks.Add(new UserBlock { BlockerId = blocker, BlockedId = blocked, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    });

    // ---- Comments ----

    [Fact]
    public async Task Comments_AreAdded_ListedOldestFirst_EditedAndDeleted_ByTheirAuthor()
    {
        var (community, alice, bob) = await CommunityAsync();
        var post = await t.PostAsync(alice.Id, community);

        var first = await bob.Client.PostAsJsonAsync($"/api/v1/posts/{post.Id}/comments", new { body = "Try a later bedtime" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var comment = await first.JsonAsync();
        Assert.Equal("Bob", comment.GetProperty("author").GetProperty("displayName").GetString());
        Assert.Equal(0, comment.GetProperty("likeCount").GetInt32());
        Assert.False(comment.TryGetProperty("authorId", out _));
        await alice.Client.PostAsJsonAsync($"/api/v1/posts/{post.Id}/comments", new { body = "Thanks!" });
        Assert.Equal(["Try a later bedtime", "Thanks!"], await CommentBodiesAsync(alice.Client, post.Id));

        var id = comment.GetProperty("id").GetGuid();
        var notMine = await alice.Client.PutAsJsonAsync($"/api/v1/comments/{id}", new { body = "Changed" });
        Assert.Equal(HttpStatusCode.Forbidden, notMine.StatusCode);
        Assert.Equal("NotAuthor", await CodeAsync(notMine));
        var edited = await bob.Client.PutAsJsonAsync($"/api/v1/comments/{id}", new { body = "Try a later bedtime, slowly" });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.NotNull((await edited.JsonAsync()).GetProperty("editedAt").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.Client.DeleteAsync($"/api/v1/comments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await bob.Client.DeleteAsync($"/api/v1/comments/{id}")).StatusCode);
        Assert.Equal(["Thanks!"], await CommentBodiesAsync(alice.Client, post.Id));
        Assert.Equal(1, await t.Db(db => db.Posts.Where(p => p.Id == post.Id).Select(p => p.CommentCount).SingleAsync()));
    }

    [Fact]
    public async Task Comments_AreForMembers_AndScreened()
    {
        var (community, alice, _) = await CommunityAsync();
        var post = await t.PostAsync(alice.Id, community);
        var outsider = await OutsiderAsync();

        var read = await outsider.GetAsync($"/api/v1/posts/{post.Id}/comments");
        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.Equal("NotAMember", await CodeAsync(read));
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync($"/api/v1/posts/{post.Id}/comments", new { body = "Hi" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.Client.GetAsync($"/api/v1/posts/{Guid.NewGuid()}/comments")).StatusCode);

        var details = await alice.Client.PostAsJsonAsync($"/api/v1/posts/{post.Id}/comments", new { body = "Call me on 07700 900123" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, details.StatusCode);
        Assert.Equal("PersonalDetailsWarning", await CodeAsync(details));
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.Client.PostAsJsonAsync($"/api/v1/posts/{post.Id}/comments", new { body = "  " })).StatusCode);
    }

    [Fact]
    public async Task ABlockedPersonsComments_AreHidden_BothWays_AndCantBeLiked()
    {
        var (community, alice, bob) = await CommunityAsync();
        var post = await t.PostAsync(alice.Id, community);
        var comment = await t.CommentAsync(bob.Id, post.Id, "Bob's tip");
        var (carolId, carolEmail) = await t.WriterAccountAsync();
        await t.JoinAsync(carolId, community);
        var carol = await factory.CookieClientAsync(carolEmail);
        Assert.Contains("Bob's tip", await CommentBodiesAsync(carol, post.Id));

        await BlockAsync(carolId, bob.Id);                      // Carol blocks Bob
        Assert.DoesNotContain("Bob's tip", await CommentBodiesAsync(carol, post.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await carol.PutAsync($"/api/v1/comments/{comment.Id}/like", null)).StatusCode);

        var (daveId, daveEmail) = await t.WriterAccountAsync();
        await t.JoinAsync(daveId, community);
        await BlockAsync(bob.Id, daveId);                       // Bob blocks Dave: Dave doesn't see Bob either
        Assert.DoesNotContain("Bob's tip", await CommentBodiesAsync(await factory.CookieClientAsync(daveEmail), post.Id));
    }

    // ---- Likes ----

    [Fact]
    public async Task LikingAPost_Twice_OrManyTimesAtOnce_CountsOnce()
    {
        var (community, alice, bob) = await CommunityAsync();
        var post = await t.PostAsync(alice.Id, community);

        var liked = await bob.Client.PutAsync($"/api/v1/posts/{post.Id}/like", null);
        Assert.Equal(HttpStatusCode.OK, liked.StatusCode);
        var json = await liked.JsonAsync();
        Assert.Equal((1, true), (json.GetProperty("likeCount").GetInt32(), json.GetProperty("isLiked").GetBoolean()));

        var together = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => bob.Client.PutAsync($"/api/v1/posts/{post.Id}/like", null)));
        Assert.All(together, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await t.Db(db => db.Posts.Where(p => p.Id == post.Id).Select(p => p.LikeCount).SingleAsync()));
        Assert.Equal(1, await t.Db(db => db.PostLikes.CountAsync(l => l.PostId == post.Id)));

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => bob.Client.DeleteAsync($"/api/v1/posts/{post.Id}/like")));
        Assert.Equal(0, await t.Db(db => db.Posts.Where(p => p.Id == post.Id).Select(p => p.LikeCount).SingleAsync()));
        var again = await (await bob.Client.DeleteAsync($"/api/v1/posts/{post.Id}/like")).JsonAsync();
        Assert.Equal((0, false), (again.GetProperty("likeCount").GetInt32(), again.GetProperty("isLiked").GetBoolean()));
    }

    [Fact]
    public async Task LikingAComment_CountsOnce_AndShowsInTheList()
    {
        var (community, alice, bob) = await CommunityAsync();
        var post = await t.PostAsync(alice.Id, community);
        var comment = await t.CommentAsync(alice.Id, post.Id);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => bob.Client.PutAsync($"/api/v1/comments/{comment.Id}/like", null)));
        await alice.Client.PutAsync($"/api/v1/comments/{comment.Id}/like", null);
        Assert.Equal(2, await t.Db(db => db.PostComments.Where(c => c.Id == comment.Id).Select(c => c.LikeCount).SingleAsync()));

        var listed = (await (await bob.Client.GetAsync($"/api/v1/posts/{post.Id}/comments")).JsonAsync()).GetProperty("items")[0];
        Assert.Equal((2, true), (listed.GetProperty("likeCount").GetInt32(), listed.GetProperty("isLiked").GetBoolean()));

        var unliked = await (await bob.Client.DeleteAsync($"/api/v1/comments/{comment.Id}/like")).JsonAsync();
        Assert.Equal((1, false), (unliked.GetProperty("likeCount").GetInt32(), unliked.GetProperty("isLiked").GetBoolean()));
    }

    [Fact]
    public async Task Likes_AreForMembers_AndOnlyOnVisibleThings()
    {
        var (community, alice, bob) = await CommunityAsync();
        var post = await t.PostAsync(alice.Id, community);
        var comment = await t.CommentAsync(alice.Id, post.Id);
        var outsider = await OutsiderAsync();

        var refused = await outsider.PutAsync($"/api/v1/posts/{post.Id}/like", null);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("NotAMember", await CodeAsync(refused));
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PutAsync($"/api/v1/comments/{comment.Id}/like", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.Client.PutAsync($"/api/v1/posts/{Guid.NewGuid()}/like", null)).StatusCode);

        await alice.Client.DeleteAsync($"/api/v1/comments/{comment.Id}");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.Client.PutAsync($"/api/v1/comments/{comment.Id}/like", null)).StatusCode);
        Assert.Equal(0, await t.Db(db => db.PostLikes.CountAsync(l => l.PostId == post.Id)));
    }

    [Fact]
    public async Task Likes_ShareOneHourlyAllowance_AcrossPostsAndComments()
    {
        var (community, alice, _) = await CommunityAsync();
        var post = await t.PostAsync(alice.Id, community);
        var comment = await t.CommentAsync(alice.Id, post.Id);
        var (bobId, bobEmail) = await t.WriterAccountAsync();
        await t.JoinAsync(bobId, community);

        await using var app = factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:LikesPerHour", "2"));
        var bob = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        (await bob.LoginAsync(bobEmail, cookies: true)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await bob.PutAsync($"/api/v1/posts/{post.Id}/like", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bob.PutAsync($"/api/v1/comments/{comment.Id}/like", null)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await bob.DeleteAsync($"/api/v1/posts/{post.Id}/like")).StatusCode);
    }
}
