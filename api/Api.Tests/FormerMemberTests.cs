using System.Net;
using System.Net.Http.Json;
using Api.Accounts;
using Api.Data.Entities;
using Api.Posting;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// The "Former member" system account (SPEC.md "Account deletion and data export"): published posts and
// comments of a deleted account are handed to it and shown as "Former member", flagged isFormerMember,
// with no way to sign in as it, get a reset link for it, or block it.
[Collection("api")]
public class FormerMemberTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    // What account deletion does with someone's published words: hands them to Former member.
    private Task HandOverAsync(Guid userId) => t.Db(async db =>
    {
        await db.Posts.Where(p => p.AuthorId == userId).ExecuteUpdateAsync(s => s.SetProperty(p => p.AuthorId, FormerMember.Id));
        await db.PostComments.Where(c => c.AuthorId == userId).ExecuteUpdateAsync(s => s.SetProperty(c => c.AuthorId, FormerMember.Id));
    });

    [Fact]
    public async Task HandedOverPostsAndComments_ShowAsFormerMember_OthersAsBefore()
    {
        var community = await t.TopicAsync();
        var leaver = await t.WriterAsync(displayName: "Leaving Lou");
        var (reader, readerEmail) = await t.WriterAccountAsync(displayName: "Reader Rae");
        await t.JoinAsync(leaver, community);
        await t.JoinAsync(reader, community);
        var post = await t.PostAsync(leaver, community, "Our bedtime routine");
        var comment = await t.CommentAsync(leaver, post.Id, "It took two weeks");
        var own = await t.PostAsync(reader, community, "Mine stays mine");
        await HandOverAsync(leaver);

        var client = await factory.CookieClientAsync(readerEmail);
        var feed = (await (await client.GetAsync($"/api/v1/communities/{community}/posts")).JsonAsync()).GetProperty("items").EnumerateArray().ToList();
        var handed = feed.Single(p => p.GetProperty("id").GetGuid() == post.Id);
        Assert.Equal("Former member", handed.GetProperty("author").GetProperty("displayName").GetString());
        Assert.True(handed.GetProperty("isFormerMember").GetBoolean());
        Assert.False(handed.GetProperty("isMine").GetBoolean());
        Assert.Equal("Our bedtime routine", handed.GetProperty("body").GetString());
        var mine = feed.Single(p => p.GetProperty("id").GetGuid() == own.Id);
        Assert.False(mine.GetProperty("isFormerMember").GetBoolean());
        Assert.Equal("Reader Rae", mine.GetProperty("author").GetProperty("displayName").GetString());

        var comments = (await (await client.GetAsync($"/api/v1/posts/{post.Id}/comments")).JsonAsync()).GetProperty("items").EnumerateArray().ToList();
        var c = comments.Single(x => x.GetProperty("id").GetGuid() == comment.Id);
        Assert.Equal("Former member", c.GetProperty("author").GetProperty("displayName").GetString());
        Assert.True(c.GetProperty("isFormerMember").GetBoolean());
        Assert.DoesNotContain("Leaving Lou", await (await client.GetAsync($"/api/v1/communities/{community}/posts")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CantBeBlocked_ButCanBeReported()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var post = await t.PostAsync(alice, community);
        var comment = await t.CommentAsync(alice, post.Id);
        await HandOverAsync(alice);

        Assert.Equal(PostingError.CannotBlockFormerMember, (await t.Svc(s => s.BlockAuthorAsync(bob, ReportTarget.Post, post.Id))).Error);
        Assert.Equal(PostingError.CannotBlockFormerMember, (await t.Svc(s => s.BlockAuthorAsync(bob, ReportTarget.Comment, comment.Id))).Error);
        Assert.False(await t.Db(db => db.UserBlocks.AnyAsync(b => b.BlockerId == bob)));
        Assert.True((await t.Svc(s => s.ReportAsync(bob, ReportTarget.Post, post.Id, "harassment", null))).Ok);
        Assert.Contains(post.Id, await t.FeedIdsAsync(bob, community));
    }

    [Fact]
    public async Task NobodyCanSignInAsFormerMember_OrGetAResetLink()
    {
        var client = factory.CreateApiClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync(FormerMember.Email, cookies: true)).StatusCode);
        (await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = FormerMember.Email })).EnsureSuccessStatusCode();
        Assert.DoesNotContain(factory.Emails.ResetLinks.Keys, k => string.Equals(k, FormerMember.Email, StringComparison.OrdinalIgnoreCase));
    }
}
