using Api.Data.Entities;
using Api.Posting;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// EngagementService against a real Postgres: likes are safe to repeat, counts stay right under
// concurrency, and who may like follows the posting rules.
[Collection("api")]
public class EngagementServiceTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private Task<PostingResult<LikeView>> Like(Guid user, Guid post) => t.Engagement(e => e.LikeAsync(user, post));
    private Task<PostingResult<LikeView>> Unlike(Guid user, Guid post) => t.Engagement(e => e.UnlikeAsync(user, post));

    // The stored count and the actual number of like rows.
    private async Task<(int Count, int Rows)> CountsAsync(Guid post) => (
        await t.Db(db => db.Posts.Where(p => p.Id == post).Select(p => p.LikeCount).SingleAsync()),
        await t.Db(db => db.PostLikes.CountAsync(l => l.PostId == post)));

    private async Task<(Guid Community, Guid Post, Guid Alice, Guid Bob)> PostWithTwoAsync()
    {
        var (community, alice, bob) = await t.CommunityWithTwoAsync();
        var post = await t.PostAsync(alice, community);
        return (community, post.Id, alice, bob);
    }

    // Members who may like, joined to the community.
    private async Task<List<Guid>> MembersAsync(Guid community, int n)
    {
        var ids = new List<Guid>();
        for (var i = 0; i < n; i++)
        {
            var id = await t.WriterAsync();
            await t.JoinAsync(id, community);
            ids.Add(id);
        }
        return ids;
    }

    [Fact]
    public async Task Like_CountsOnce_AndShowsIsLiked()
    {
        var (_, post, alice, bob) = await PostWithTwoAsync();

        var liked = await Like(bob, post);

        Assert.Equal(new LikeView(post, 1, true), liked.Value);
        Assert.True((await t.Svc(s => s.GetPostAsync(bob, post))).Value!.IsLiked);
        Assert.False((await t.Svc(s => s.GetPostAsync(alice, post))).Value!.IsLiked);
        Assert.Equal(1, (await t.Svc(s => s.GetPostAsync(alice, post))).Value!.LikeCount);
    }

    [Fact]
    public async Task LikeTwice_ChangesNothing()
    {
        var (_, post, _, bob) = await PostWithTwoAsync();

        await Like(bob, post);
        var again = await Like(bob, post);

        Assert.Equal(new LikeView(post, 1, true), again.Value);
        Assert.Equal((1, 1), await CountsAsync(post));
    }

    [Fact]
    public async Task Unlike_RemovesTheLike()
    {
        var (_, post, _, bob) = await PostWithTwoAsync();
        await Like(bob, post);

        var unliked = await Unlike(bob, post);

        Assert.Equal(new LikeView(post, 0, false), unliked.Value);
        Assert.Equal((0, 0), await CountsAsync(post));
    }

    [Fact]
    public async Task UnlikeWithoutLiking_ChangesNothing()
    {
        var (_, post, alice, bob) = await PostWithTwoAsync();
        await Like(alice, post);

        var r = await Unlike(bob, post);

        Assert.Equal(new LikeView(post, 1, false), r.Value);
        Assert.Equal((1, 1), await CountsAsync(post));
    }

    [Fact]
    public async Task ManyPeopleLikingAtOnce_AreAllCounted()
    {
        var (community, post, _, _) = await PostWithTwoAsync();
        var members = await MembersAsync(community, 12);

        await Task.WhenAll(members.Select(m => Like(m, post)));

        Assert.Equal((12, 12), await CountsAsync(post));
    }

    [Fact]
    public async Task OnePersonLikingManyTimesAtOnce_CountsOnce()
    {
        var (_, post, _, bob) = await PostWithTwoAsync();

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Like(bob, post)));

        Assert.Equal((1, 1), await CountsAsync(post));
    }

    [Fact]
    public async Task LikesAndUnlikesAtOnce_LeaveTheCountMatchingTheRows()
    {
        var (community, post, _, _) = await PostWithTwoAsync();
        var members = await MembersAsync(community, 8);
        await Task.WhenAll(members.Take(4).Select(m => Like(m, post)));

        // The first four unlike (twice each) while the rest like (twice each), all together.
        await Task.WhenAll(members.Take(4).SelectMany(m => new[] { Unlike(m, post), Unlike(m, post) })
            .Concat(members.Skip(4).SelectMany(m => new[] { Like(m, post), Like(m, post) })));

        Assert.Equal((4, 4), await CountsAsync(post));
    }

    [Fact]
    public async Task Like_FollowsWhoMayReadAndWrite()
    {
        var (_, post, _, bob) = await PostWithTwoAsync();
        var outsider = await t.WriterAsync();

        Assert.Equal(PostingError.NotAMember, (await Like(outsider, post)).Error);
        Assert.Equal(PostingError.PostNotFound, (await Like(bob, Guid.NewGuid())).Error);

        await t.Db(db => db.Users.Where(u => u.Id == bob).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UserStatus.Suspended)));
        Assert.Equal(PostingError.AccountSuspended, (await Like(bob, post)).Error);
        Assert.Equal((0, 0), await CountsAsync(post));
    }

    [Fact]
    public async Task Like_ArchivedCommunity_IsReadOnly()
    {
        var (community, post, _, bob) = await PostWithTwoAsync();
        await t.Db(db => db.Communities.Where(c => c.Id == community).ExecuteUpdateAsync(s => s.SetProperty(c => c.ArchivedAt, DateTimeOffset.UtcNow)));

        Assert.Equal(PostingError.CommunityArchived, (await Like(bob, post)).Error);
        Assert.Equal(PostingError.CommunityArchived, (await Unlike(bob, post)).Error);
    }

    [Fact]
    public async Task Like_DeletedOrPendingPosts_CanNotBeLiked()
    {
        var (community, post, alice, bob) = await PostWithTwoAsync();
        var pending = await t.PostAsync(alice, community, "Some nights I want to hurt myself.");
        await t.Svc(s => s.DeletePostAsync(alice, post));

        Assert.Equal(PostingError.PostNotFound, (await Like(bob, post)).Error);
        Assert.Equal(PostingError.PostNotFound, (await Like(bob, pending.Id)).Error); // hidden from others
        Assert.Equal(PostingError.PostAwaitingReview, (await Like(alice, pending.Id)).Error);
    }

    [Fact]
    public async Task Like_BlockedEitherWay_IsNotFound()
    {
        var (community, post, alice, bob) = await PostWithTwoAsync();
        var bobPost = await t.PostAsync(bob, community, "from Bob");
        await t.Svc(s => s.BlockAuthorAsync(alice, ReportTarget.Post, bobPost.Id));

        Assert.Equal(PostingError.PostNotFound, (await Like(bob, post)).Error);
        Assert.Equal(PostingError.PostNotFound, (await Like(alice, bobPost.Id)).Error);
    }

    [Fact]
    public async Task Like_LockedPost_StillWorks()
    {
        var (_, post, _, bob) = await PostWithTwoAsync();
        var admin = await t.IdOfAsync(await factory.AdminEmailAsync());
        await t.Svc(s => s.SetLockedAsync(admin, post, true));

        Assert.True((await Like(bob, post)).Ok);
    }

    [Fact]
    public async Task Like_NeverRevealsWhoLiked()
    {
        var (_, post, alice, bob) = await PostWithTwoAsync();
        await Like(bob, post);

        var view = (await t.Svc(s => s.GetPostAsync(alice, post))).Value!;
        var json = System.Text.Json.JsonSerializer.Serialize(view);

        Assert.DoesNotContain(bob.ToString(), json);
        Assert.DoesNotContain("Bob", json);
    }
}
