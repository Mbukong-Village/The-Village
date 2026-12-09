using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Audit;
using Api.Data.Entities;
using Api.Posting;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// Community Team posts (SPEC.md Sprint 4): Admins publish them as the system account, at once, labelled
// isTeam; the audit log, never the post, says which Admin wrote it.
[Collection("api")]
public class TeamPostTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private static string PathFor(Guid community) => $"/api/v1/admin/communities/{community}/team-posts";

    private async Task<HttpClient> AdminAsync() => await factory.CookieClientAsync(await factory.AdminEmailAsync());

    [Fact]
    public async Task Admin_Publishes_AsCommunityTeam_SeenByMembersAtOnce_EvenWithReviewOn()
    {
        // Review on, as in the app: team posts still skip the queue.
        await using var app = factory.WithWebHostBuilder(b => b.UseSetting("Posting:ReviewAllPosts", "true"));
        var admin = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        (await admin.LoginAsync(await factory.AdminEmailAsync(), cookies: true)).EnsureSuccessStatusCode();
        var (community, alice, _) = await t.CommunityWithTwoAsync();

        var res = await admin.PostAsJsonAsync(PathFor(community), new { body = "  Welcome to the room!  " });

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var post = await res.JsonAsync();
        Assert.True(post.GetProperty("isTeam").GetBoolean());
        Assert.False(post.GetProperty("isPending").GetBoolean());
        Assert.False(post.GetProperty("isMine").GetBoolean());
        Assert.Equal(TeamAccount.DisplayName, post.GetProperty("author").GetProperty("displayName").GetString());
        Assert.Equal("Welcome to the room!", post.GetProperty("body").GetString());

        var id = post.GetProperty("id").GetGuid();
        var seen = (await t.Svc(s => s.FeedAsync(alice, community))).Value!.Items.Single(p => p.Id == id);
        Assert.True(seen.IsTeam);
        Assert.Equal(TeamAccount.DisplayName, seen.Author.DisplayName);
    }

    [Fact]
    public async Task MembersPosts_AreNotTeamPosts()
    {
        var (community, alice, _) = await t.CommunityWithTwoAsync();
        Assert.False((await t.PostAsync(alice, community)).IsTeam);
    }

    [Fact]
    public async Task IsAudited_WithTheAdmin_ThePost_AndTheCommunity_ButNoText()
    {
        var admin = await AdminAsync();
        var adminId = await t.IdOfAsync(await factory.AdminEmailAsync());
        var community = await t.TopicAsync();

        var res = await admin.PostAsJsonAsync(PathFor(community), new { body = "Secret-ish team words" });
        var postId = (await res.JsonAsync()).GetProperty("id").GetGuid();

        var entry = await t.Db(db => db.AuditLog.AsNoTracking().SingleAsync(a => a.TargetId == postId));
        Assert.Equal(AuditActions.TeamPostPublished, entry.Action);
        Assert.Equal("post", entry.TargetType);
        Assert.Equal(adminId, entry.ActorId);
        Assert.Equal(community, JsonDocument.Parse(entry.Details).RootElement.GetProperty("communityId").GetGuid());
        Assert.DoesNotContain("team words", entry.Details);
        Assert.Equal(TeamAccount.Id, await t.Db(db => db.Posts.Where(p => p.Id == postId).Select(p => p.AuthorId).SingleAsync()));
    }

    [Theory]
    [InlineData("Parent")]
    [InlineData("Moderator")]
    public async Task OnlyAdmins_CanPublish(string role)
    {
        var (id, email) = await t.WriterAccountAsync();
        if (role == "Moderator")
            (await (await AdminAsync()).PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Moderator" })).EnsureSuccessStatusCode();
        var community = await t.TopicAsync();
        await t.JoinAsync(id, community);

        var res = await (await factory.CookieClientAsync(email)).PostAsJsonAsync(PathFor(community), new { body = "Hello" });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.False(await t.Db(db => db.Posts.AnyAsync(p => p.CommunityId == community)));
    }

    [Fact]
    public async Task MissingOrArchivedCommunity_IsNotFound_AndEmptyText_IsRefused()
    {
        var admin = await AdminAsync();
        var archived = await t.TopicAsync();
        await t.Db(db => db.Communities.Where(c => c.Id == archived)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ArchivedAt, DateTimeOffset.UtcNow)));

        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync(PathFor(Guid.NewGuid()), new { body = "Hi" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync(PathFor(archived), new { body = "Hi" })).StatusCode);

        var empty = await admin.PostAsJsonAsync(PathFor(await t.TopicAsync()), new { body = "   " });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("BodyEmpty", (await empty.JsonAsync()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task TeamPosts_CantBeBlocked()
    {
        var admin = await AdminAsync();
        var (community, alice, _) = await t.CommunityWithTwoAsync();
        var postId = (await (await admin.PostAsJsonAsync(PathFor(community), new { body = "Hello all" })).JsonAsync()).GetProperty("id").GetGuid();

        Assert.Equal(PostingError.CannotBlockTeam, (await t.Svc(s => s.BlockAuthorAsync(alice, ReportTarget.Post, postId))).Error);
        Assert.Contains(postId, await t.FeedIdsAsync(alice, community));
    }

    [Fact]
    public async Task NobodyCanSignInAsTheTeam_OrGetAResetLink()
    {
        var client = factory.CreateApiClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync(TeamAccount.Email, cookies: true)).StatusCode);
        (await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = TeamAccount.Email })).EnsureSuccessStatusCode();
        Assert.DoesNotContain(factory.Emails.ResetLinks.Keys, k => string.Equals(k, TeamAccount.Email, StringComparison.OrdinalIgnoreCase));
    }
}
