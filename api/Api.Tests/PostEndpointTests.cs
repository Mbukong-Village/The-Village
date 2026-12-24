using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// The post endpoints over HTTP: the feed, create, read, edit and delete, with their status codes,
// the post fields, and what is never returned.
[Collection("api")]
public class PostEndpointTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private static string Feed(Guid community) => $"/api/v1/communities/{community}/posts";
    private static string Post(Guid post) => $"/api/v1/posts/{post}";

    private record Member(Guid Id, string Email, HttpClient Client);

    private async Task<Member> MemberAsync(Guid community, string? displayName = null, string role = Role.Parent)
    {
        var (id, email) = await t.WriterAccountAsync(role, displayName);
        await t.JoinAsync(id, community);
        return new Member(id, email, await factory.CookieClientAsync(email));
    }

    private async Task<Member> OutsiderAsync()
    {
        var (id, email) = await t.WriterAccountAsync();
        return new Member(id, email, await factory.CookieClientAsync(email));
    }

    private static Task<HttpResponseMessage> PostTo(HttpClient c, Guid community, string body, bool confirmed = false) =>
        c.PostAsJsonAsync(Feed(community), new { body, confirmed });

    private static async Task<JsonElement> CreateAsync(HttpClient c, Guid community, string body = "Any tips for naps?")
    {
        var res = await PostTo(c, community, body);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return await res.JsonAsync();
    }

    private static async Task<List<Guid>> FeedIdsAsync(HttpClient c, Guid community)
    {
        var res = await c.GetAsync(Feed(community));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return [.. (await res.JsonAsync()).GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetGuid())];
    }

    // Checks the status and code, and returns the problem for further checks.
    private static async Task<JsonElement> AssertProblem(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        Assert.Equal(status, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        var problem = await res.JsonAsync();
        Assert.Equal(code, problem.GetProperty("title").GetString());
        return problem;
    }

    // ---- Creating and reading ----

    [Fact]
    public async Task Member_CreatesAPost_WithExactlyTheExpectedFields()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community, "Alice");

        var res = await PostTo(alice.Client, community, "  Any tips for naps?  ");

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var post = await res.JsonAsync();
        Assert.Equal($"/api/v1/posts/{post.GetProperty("id").GetGuid()}", res.Headers.Location?.OriginalString);
        Assert.Equal(
            ["id", "communityId", "author", "body", "createdAt", "editedAt", "likeCount", "commentCount", "isLiked", "isMine", "isPending", "isLocked", "isRejected", "rejectionReason", "isTeam", "images", "isFormerMember"],
            post.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["displayName"], post.GetProperty("author").EnumerateObject().Select(p => p.Name));
        Assert.Equal("Alice", post.GetProperty("author").GetProperty("displayName").GetString());
        Assert.Equal("Any tips for naps?", post.GetProperty("body").GetString());
        Assert.Equal(JsonValueKind.Null, post.GetProperty("editedAt").ValueKind);
        Assert.Equal(0, post.GetProperty("likeCount").GetInt32());
        Assert.Equal(0, post.GetProperty("commentCount").GetInt32());
        Assert.False(post.GetProperty("isLiked").GetBoolean());
        Assert.True(post.GetProperty("isMine").GetBoolean());
        Assert.False(post.GetProperty("isPending").GetBoolean());
    }

    [Fact]
    public async Task Feed_IsNewestFirst_TwentyAPage_PagedByCursor()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var created = new List<Guid>();
        for (var i = 0; i < 23; i++) created.Add((await CreateAsync(alice.Client, community, $"post {i}")).GetProperty("id").GetGuid());

        var first = await (await alice.Client.GetAsync(Feed(community))).JsonAsync();
        var cursor = first.GetProperty("nextCursor").GetString();
        var second = await (await alice.Client.GetAsync($"{Feed(community)}?cursor={Uri.EscapeDataString(cursor!)}")).JsonAsync();

        var ids = first.GetProperty("items").EnumerateArray().Concat(second.GetProperty("items").EnumerateArray())
            .Select(p => p.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(20, first.GetProperty("items").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);
        Assert.Equal(Enumerable.Reverse(created), ids);
    }

    [Fact]
    public async Task Member_ReadsAPost_AndSeesTheirLikeAndOwnership()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var id = (await CreateAsync(alice.Client, community)).GetProperty("id").GetGuid();
        await t.Engagement(e => e.LikeAsync(bob.Id, id));

        var asBob = await (await bob.Client.GetAsync(Post(id))).JsonAsync();
        var asAlice = await (await alice.Client.GetAsync(Post(id))).JsonAsync();

        Assert.True(asBob.GetProperty("isLiked").GetBoolean());
        Assert.False(asBob.GetProperty("isMine").GetBoolean());
        Assert.False(asAlice.GetProperty("isLiked").GetBoolean());
        Assert.True(asAlice.GetProperty("isMine").GetBoolean());
        Assert.Equal(1, asAlice.GetProperty("likeCount").GetInt32());
    }

    // ---- Non-members ----

    [Fact]
    public async Task NonMember_CanNotReadOrPost()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community, "Alice");
        var id = (await CreateAsync(alice.Client, community, "Members-only news")).GetProperty("id").GetGuid();
        var outsider = await OutsiderAsync();

        await AssertProblem(await outsider.Client.GetAsync(Feed(community)), HttpStatusCode.Forbidden, "NotAMember");
        await AssertProblem(await PostTo(outsider.Client, community, "Let me in"), HttpStatusCode.Forbidden, "NotAMember");

        var problem = await AssertProblem(await outsider.Client.GetAsync(Post(id)), HttpStatusCode.Forbidden, "NotAMember");
        Assert.Equal(community, problem.GetProperty("communityId").GetGuid());
        var text = problem.GetRawText();
        Assert.DoesNotContain("Members-only news", text);
        Assert.DoesNotContain("Alice", text);
        Assert.DoesNotContain(id.ToString(), text);
        Assert.Equal(0, await t.Db(db => db.Posts.CountAsync(p => p.CommunityId == community && p.AuthorId == outsider.Id)));
    }

    // ---- Blocking ----

    [Fact]
    public async Task BlockedUsersPosts_AreHidden_BothWays()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var alicePost = (await CreateAsync(alice.Client, community, "from Alice")).GetProperty("id").GetGuid();
        var bobPost = (await CreateAsync(bob.Client, community, "from Bob")).GetProperty("id").GetGuid();

        await t.Svc(s => s.BlockAuthorAsync(alice.Id, ReportTarget.Post, bobPost));

        Assert.DoesNotContain(bobPost, await FeedIdsAsync(alice.Client, community));
        Assert.DoesNotContain(alicePost, await FeedIdsAsync(bob.Client, community));
        await AssertProblem(await alice.Client.GetAsync(Post(bobPost)), HttpStatusCode.NotFound, "PostNotFound");
        await AssertProblem(await bob.Client.GetAsync(Post(alicePost)), HttpStatusCode.NotFound, "PostNotFound");
    }

    // ---- Pending ----

    [Fact]
    public async Task PendingPost_IsVisibleOnlyToItsAuthor()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);

        var pending = await CreateAsync(alice.Client, community, "Some nights I want to hurt myself.");
        var id = pending.GetProperty("id").GetGuid();

        Assert.True(pending.GetProperty("isPending").GetBoolean());
        Assert.Contains(id, await FeedIdsAsync(alice.Client, community));
        Assert.True((await (await alice.Client.GetAsync(Post(id))).JsonAsync()).GetProperty("isPending").GetBoolean());
        Assert.DoesNotContain(id, await FeedIdsAsync(bob.Client, community));
        await AssertProblem(await bob.Client.GetAsync(Post(id)), HttpStatusCode.NotFound, "PostNotFound");
    }

    // ---- Editing and deleting ----

    [Fact]
    public async Task Author_Edits_AndTheEditIsShown()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var id = (await CreateAsync(alice.Client, community, "Original")).GetProperty("id").GetGuid();

        var res = await alice.Client.PutAsJsonAsync(Post(id), new { body = "<b>Edited</b> text" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var post = await res.JsonAsync();
        Assert.Equal("Edited text", post.GetProperty("body").GetString());
        Assert.NotEqual(JsonValueKind.Null, post.GetProperty("editedAt").ValueKind);
    }

    [Fact]
    public async Task User_CanNotEditOrDeleteSomeoneElsesPost()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var id = (await CreateAsync(alice.Client, community, "Alice's words")).GetProperty("id").GetGuid();

        await AssertProblem(await bob.Client.PutAsJsonAsync(Post(id), new { body = "Bob's words" }), HttpStatusCode.Forbidden, "NotAuthor");
        await AssertProblem(await bob.Client.DeleteAsync(Post(id)), HttpStatusCode.Forbidden, "NotAuthor");

        var post = await (await alice.Client.GetAsync(Post(id))).JsonAsync();
        Assert.Equal("Alice's words", post.GetProperty("body").GetString());
        Assert.Equal(JsonValueKind.Null, post.GetProperty("editedAt").ValueKind);
    }

    [Fact]
    public async Task DeletedPost_Is404_ForEveryone()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        var bob = await MemberAsync(community);
        var id = (await CreateAsync(alice.Client, community)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await alice.Client.DeleteAsync(Post(id))).StatusCode);

        await AssertProblem(await alice.Client.GetAsync(Post(id)), HttpStatusCode.NotFound, "PostNotFound");
        await AssertProblem(await bob.Client.GetAsync(Post(id)), HttpStatusCode.NotFound, "PostNotFound");
        await AssertProblem(await alice.Client.PutAsJsonAsync(Post(id), new { body = "back" }), HttpStatusCode.NotFound, "PostNotFound");
        await AssertProblem(await alice.Client.DeleteAsync(Post(id)), HttpStatusCode.NotFound, "PostNotFound");
        await AssertProblem(await (await OutsiderAsync()).Client.GetAsync(Post(id)), HttpStatusCode.NotFound, "PostNotFound");
        Assert.DoesNotContain(id, await FeedIdsAsync(bob.Client, community));
    }

    [Fact]
    public async Task UnknownPostOrCommunity_Is404()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);

        await AssertProblem(await alice.Client.GetAsync(Post(Guid.NewGuid())), HttpStatusCode.NotFound, "PostNotFound");
        await AssertProblem(await alice.Client.GetAsync(Feed(Guid.NewGuid())), HttpStatusCode.NotFound, "CommunityNotFound");
    }

    // ---- Text and screening ----

    [Theory]
    [InlineData("   ", "BodyEmpty")]
    [InlineData(null, "BodyEmpty")]
    [InlineData("TOO_LONG", "BodyTooLong")]
    public async Task InvalidText_Is400(string? body, string code)
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);

        var res = await alice.Client.PostAsJsonAsync(Feed(community), new { body = body == "TOO_LONG" ? new string('a', 2001) : body });

        await AssertProblem(res, HttpStatusCode.BadRequest, code);
    }

    [Fact]
    public async Task BlockedText_Is422_AndPersonalDetailsNeedConfirming()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community);
        const string details = "Crib free from 12 Oak Street, call 555-123-4567";

        await AssertProblem(await PostTo(alice.Client, community, "buy followers now"), HttpStatusCode.UnprocessableEntity, "ContentBlocked");

        var problem = await AssertProblem(await PostTo(alice.Client, community, details), HttpStatusCode.UnprocessableEntity, "PersonalDetailsWarning");
        Assert.Equal(["PhoneNumber", "StreetAddress"], problem.Strings("personalDetails"));
        Assert.DoesNotContain("Oak", problem.GetRawText());

        Assert.Equal(HttpStatusCode.Created, (await PostTo(alice.Client, community, details, confirmed: true)).StatusCode);
    }

    [Fact]
    public async Task PostingNeedsTheHouseRules_AndAVerifiedEmail()
    {
        var community = await t.TopicAsync();
        var email = await factory.CreateUserAsync();
        var id = await t.IdOfAsync(email);
        await t.JoinAsync(id, community);
        var client = await factory.CookieClientAsync(email);

        await AssertProblem(await PostTo(client, community, "hi"), HttpStatusCode.Forbidden, "HouseRulesNotAccepted");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Feed(community))).StatusCode); // reading is fine

        await t.Svc(s => s.AcceptHouseRulesAsync(id, 1));
        await t.Db(db => db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, false)));
        await AssertProblem(await PostTo(client, community, "hi"), HttpStatusCode.Forbidden, "EmailUnverified");
    }

    // ---- Who may call ----

    [Fact]
    public async Task SignedOut_Is401_AndAccountsWithoutARole_Are403()
    {
        var community = await t.TopicAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().GetAsync(Feed(community))).StatusCode);

        // Asked to be a Mentor, not approved yet: no role. Even with a membership row and the house
        // rules accepted, only the role check stands in the way.
        var pendingMentor = await factory.CreateUserAsync(Role.Mentor);
        var id = await t.IdOfAsync(pendingMentor);
        await t.JoinAsync(id, community);
        await t.Svc(s => s.AcceptHouseRulesAsync(id, 1));
        var client = await factory.CookieClientAsync(pendingMentor);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Feed(community))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostTo(client, community, "hi")).StatusCode);
    }

    [Fact]
    public async Task ApprovedMentor_PostsInATopicCommunity()
    {
        var community = await t.TopicAsync();
        var mentor = await MemberAsync(community, "Morgan", Role.Mentor);

        var post = await CreateAsync(mentor.Client, community, "Happy to help with sleep questions.");

        Assert.Equal("Morgan", post.GetProperty("author").GetProperty("displayName").GetString());
    }

    // ---- Privacy ----

    [Fact]
    public async Task Responses_NeverIncludeEmails_RealNames_OrChildDetails()
    {
        var community = await t.TopicAsync();
        var alice = await MemberAsync(community, "Ally");
        var bob = await MemberAsync(community);
        await t.Db(db => db.Profiles.Where(p => p.UserId == alice.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.FirstName, "Alexandra").SetProperty(p => p.LastName, "Quimby")));
        await alice.Client.AddChildAsync("Pumpkin", 7);
        var id = (await CreateAsync(alice.Client, community)).GetProperty("id").GetGuid();

        var bodies = new[]
        {
            await (await bob.Client.GetAsync(Feed(community))).Content.ReadAsStringAsync(),
            await (await bob.Client.GetAsync(Post(id))).Content.ReadAsStringAsync(),
            await (await alice.Client.GetAsync(Post(id))).Content.ReadAsStringAsync(),
        };

        foreach (var body in bodies)
        {
            Assert.Contains("Ally", body);
            foreach (var secret in new[] { alice.Email, bob.Email, "Alexandra", "Quimby", "Pumpkin", alice.Id.ToString(), bob.Id.ToString(), "@" })
                Assert.DoesNotContain(secret, body, StringComparison.OrdinalIgnoreCase);
        }
    }
}
