using Api.Audit;
using Api.Data;
using Api.Data.Entities;
using Api.Posting;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// seed-starter-posts: three Community Team posts per active Topic community, once.
[Collection("api")]
public class StarterPostsTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private async Task<StarterPostsResult> SeedAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<StarterPosts>().SeedAsync();
    }

    private Task<List<Post>> PostsIn(Guid community) =>
        t.Db(db => db.Posts.AsNoTracking().Where(p => p.CommunityId == community).ToListAsync());

    [Fact]
    public async Task AddsThreeWrittenTeamPosts_ToEachActiveTopic_ShownToMembersWithTheWelcomeFirst()
    {
        var (community, alice, _) = await t.CommunityWithTwoAsync();

        await SeedAsync();

        var posts = await PostsIn(community);
        Assert.Equal(3, posts.Count);
        Assert.All(posts, p =>
        {
            Assert.Equal(TeamAccount.Id, p.AuthorId);
            Assert.Equal(ContentStatus.Published, p.Status);
            Assert.DoesNotContain(JourneySeed.Marker, p.Body);
        });
        var feed = (await t.Svc(s => s.FeedAsync(alice, community))).Value!.Items;
        Assert.Equal(3, feed.Count);
        Assert.All(feed, p => Assert.True(p.IsTeam));
        Assert.Contains("Welcome to", feed[0].Body);
        Assert.Contains(feed[0].Body, posts.Single(p => p.Id == StarterPosts.IdFor(community, 1)).Body);
    }

    [Fact]
    public async Task RunningAgain_AddsNothing_AndADeletedStarterPostStaysDeleted()
    {
        var community = await t.TopicAsync();
        await SeedAsync();
        var first = StarterPosts.IdFor(community, 1);
        await t.Db(db => db.Posts.Where(p => p.Id == first).ExecuteUpdateAsync(s => s.SetProperty(p => p.DeletedAt, DateTimeOffset.UtcNow)));
        var entries = await t.Db(db => db.AuditLog.CountAsync(a => a.Action == AuditActions.StarterPostsSeeded));

        var again = await SeedAsync();

        Assert.Equal(0, again.Added);
        Assert.Equal(3, (await PostsIn(community)).Count);
        Assert.NotNull((await PostsIn(community)).Single(p => p.Id == first).DeletedAt);
        Assert.Equal(entries, await t.Db(db => db.AuditLog.CountAsync(a => a.Action == AuditActions.StarterPostsSeeded)));
    }

    [Fact]
    public async Task UntouchedFirstDrafts_GetTheWrittenText_ButEditedOrDeletedPostsAreLeftAlone()
    {
        var community = await t.TopicAsync();
        await SeedAsync();
        var (welcome, tip, rules) = (StarterPosts.IdFor(community, 1), StarterPosts.IdFor(community, 2), StarterPosts.IdFor(community, 3));
        const string draft = "[PLACEHOLDER] old text";
        await t.Db(db => db.Posts.Where(p => p.Id == welcome || p.Id == tip || p.Id == rules).ExecuteUpdateAsync(s => s.SetProperty(p => p.Body, draft)));
        await t.Db(db => db.Posts.Where(p => p.Id == tip).ExecuteUpdateAsync(s => s.SetProperty(p => p.EditedAt, DateTimeOffset.UtcNow)));
        await t.Db(db => db.Posts.Where(p => p.Id == rules).ExecuteUpdateAsync(s => s.SetProperty(p => p.DeletedAt, DateTimeOffset.UtcNow)));

        var again = await SeedAsync();

        Assert.Equal(0, again.Added);
        Assert.True(again.Updated >= 1);
        var posts = (await PostsIn(community)).ToDictionary(p => p.Id, p => p.Body);
        Assert.StartsWith("Welcome to ", posts[welcome]);
        Assert.Equal(draft, posts[tip]);
        Assert.Equal(draft, posts[rules]);
    }

    [Fact]
    public async Task SkipsMonthly_Archived_AndInactive_Communities()
    {
        var archived = await t.TopicAsync();
        var inactive = await t.TopicAsync();
        await t.Db(db => db.Communities.Where(c => c.Id == archived).ExecuteUpdateAsync(s => s.SetProperty(c => c.ArchivedAt, DateTimeOffset.UtcNow)));
        await t.Db(db => db.Communities.Where(c => c.Id == inactive).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsActive, false)));
        var monthly = await t.Db(db => db.Communities.Where(c => c.Kind == CommunityKind.Monthly).Select(c => c.Id).FirstAsync());

        await SeedAsync();

        Assert.Empty(await PostsIn(archived));
        Assert.Empty(await PostsIn(inactive));
        Assert.DoesNotContain(await PostsIn(monthly), p => p.AuthorId == TeamAccount.Id);
    }

    [Fact]
    public async Task IsAudited_WithCountsOnly_AndNoActor()
    {
        await t.TopicAsync();
        var result = await SeedAsync();

        Assert.True(result.Added >= 3);
        var entry = await t.Db(db => db.AuditLog.AsNoTracking().Where(a => a.Action == AuditActions.StarterPostsSeeded)
            .OrderByDescending(a => a.CreatedAt).FirstAsync());
        Assert.Null(entry.ActorId);
        Assert.Contains($"\"added\":{result.Added}", entry.Details.Replace(" ", ""));
    }
}
