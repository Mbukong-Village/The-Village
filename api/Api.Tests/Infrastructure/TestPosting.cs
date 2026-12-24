using Api.Data;
using Api.Data.Entities;
using Api.Posting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests.Infrastructure;

// Shared setup for the posting tests: users who may post, Topic communities, memberships, posts and
// comments, and services resolved in their own scope (like separate requests).
public class TestPosting(ApiFactory factory)
{
    public async Task<T> Engagement<T>(Func<EngagementService, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<EngagementService>());
    }

    public async Task<T> Svc<T>(Func<PostService, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<PostService>());
    }

    public async Task<T> Db<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public Task Db(Func<AppDbContext, Task> work) => Db<bool>(async db => { await work(db); return true; });

    public Task<Guid> IdOfAsync(string email) =>
        Db(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());

    // A user who may post: verified (by CreateUserAsync), with the house rules accepted.
    public async Task<Guid> WriterAsync(string role = Role.Parent, string? displayName = null) =>
        (await WriterAccountAsync(role, displayName)).Id;

    // The same, with the email so a test can sign in over HTTP.
    public async Task<(Guid Id, string Email)> WriterAccountAsync(string role = Role.Parent, string? displayName = null)
    {
        var email = role is Role.Mentor or Role.Specialist ? await factory.ApprovedAsync(role) : await factory.CreateUserAsync(role);
        var id = await IdOfAsync(email);
        var version = (await Svc(s => s.HouseRulesAsync(id))).Version;
        Assert.True((await Svc(s => s.AcceptHouseRulesAsync(id, version))).Ok);
        if (displayName is not null)
            await Db(db => db.Profiles.Where(p => p.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.DisplayName, displayName)));
        return (id, email);
    }

    public Task<Guid> TopicAsync() => Db(async db =>
    {
        var c = new Community
        {
            Id = Guid.NewGuid(), Name = $"Posting topic {Guid.NewGuid():N}", Kind = CommunityKind.Topic, IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Communities.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    });

    public Task JoinAsync(Guid userId, Guid communityId) => Db(async db =>
    {
        db.CommunityMemberships.Add(new CommunityMembership
        {
            Id = Guid.NewGuid(), UserId = userId, CommunityId = communityId, JoinedAt = DateTimeOffset.UtcNow, Source = MembershipSource.Joined,
        });
        await db.SaveChangesAsync();
    });

    // A topic with two members who may both post.
    public async Task<(Guid Community, Guid Alice, Guid Bob)> CommunityWithTwoAsync()
    {
        var community = await TopicAsync();
        var alice = await WriterAsync(displayName: "Alice");
        var bob = await WriterAsync(displayName: "Bob");
        await JoinAsync(alice, community);
        await JoinAsync(bob, community);
        return (community, alice, bob);
    }

    public async Task<PostView> PostAsync(Guid user, Guid community, string body = "Any tips for naps?")
    {
        var r = await Svc(s => s.CreatePostAsync(user, community, new PostInput(body)));
        Assert.True(r.Ok, $"post refused: {r.Error}");
        return r.Value!;
    }

    public async Task<CommentView> CommentAsync(Guid user, Guid post, string body = "Same here!")
    {
        var r = await Svc(s => s.AddCommentAsync(user, post, new PostInput(body)));
        Assert.True(r.Ok, $"comment refused: {r.Error}");
        return r.Value!;
    }

    public async Task<List<Guid>> FeedIdsAsync(Guid user, Guid community) =>
        (await Svc(s => s.FeedAsync(user, community))).Value!.Items.Select(p => p.Id).ToList();
}
