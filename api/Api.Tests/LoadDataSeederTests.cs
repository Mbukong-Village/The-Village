using System.Net;
using Api.Data;
using Api.Data.Entities;
using Api.Staging;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Api.Tests;

// `seed-load-data` (SPEC.md Sprint 12, "Launch checks"), run small with its own email prefix,
// since tests share one database.
[Collection("api")]
public class LoadDataSeederTests(ApiFactory factory)
{
    private const int Users = 40, Posts = 120, Comments = 300, Likes = 200;

    private static string NewPrefix() => "lt" + Guid.NewGuid().ToString("N")[..8];

    private async Task<LoadDataResult> SeedAsync(string prefix, string environment = "Staging")
    {
        using var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var settings = Options.Create(new LoadDataSettings { Users = Users, Posts = Posts, Comments = Comments, Likes = Likes, EmailPrefix = prefix });
        var seeder = new LoadDataSeeder(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<IPasswordHasher<User>>(),
            new Env(environment), settings, sp.GetRequiredService<TimeProvider>());
        return await seeder.SeedAsync();
    }

    private async Task<T> Db<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static string Pattern(string prefix) => $"{prefix}-%@village.test";

    [Fact]
    public async Task Seeds_the_asked_for_accounts_with_roles_profiles_and_families()
    {
        var prefix = NewPrefix();
        var r = await SeedAsync(prefix);

        Assert.False(r.AlreadySeeded);
        Assert.Equal(Users, r.Users);
        var users = await Db(db => db.Users.Where(u => EF.Functions.Like(u.Email!, Pattern(prefix)))
            .Select(u => new { u.Id, u.Status, u.EmailConfirmed, u.EmailVerifiedAt, Profile = u.Profile != null && u.Profile.ProfileCompletedAt != null,
                Roles = u.UserRoles.Select(ur => ur.Role.Name).ToList() }).ToListAsync());
        Assert.Equal(Users, users.Count);
        Assert.All(users, u =>
        {
            Assert.Equal(UserStatus.Active, u.Status);
            Assert.True(u.EmailConfirmed);
            Assert.NotNull(u.EmailVerifiedAt);
            Assert.True(u.Profile);
            Assert.Single(u.Roles);
        });
        // 80% Parents, 10% Mentors, 10% Specialists.
        Assert.Equal(32, users.Count(u => u.Roles[0] == Role.Parent));
        Assert.Equal(4, users.Count(u => u.Roles[0] == Role.Mentor));
        Assert.Equal(4, users.Count(u => u.Roles[0] == Role.Specialist));

        var ids = users.Select(u => u.Id).ToList();
        var families = await Db(db => db.Families.Where(f => ids.Contains(f.OwnerUserId))
            .Select(f => f.Children.Count).ToListAsync());
        Assert.Equal(32, families.Count);
        Assert.Equal(r.Families, families.Count);
        Assert.All(families, n => Assert.InRange(n, 1, 3));
        Assert.Equal(r.Children, families.Sum());
        Assert.True(families.Distinct().Count() > 1, "children per family should vary");
    }

    [Fact]
    public async Task Posts_comments_and_likes_are_by_members_and_counters_match_the_rows()
    {
        var prefix = NewPrefix();
        var r = await SeedAsync(prefix);
        Assert.Equal(Posts, r.Posts);
        Assert.Equal(Comments, r.Comments);
        Assert.Equal(Likes, r.Likes);

        var ids = await Db(db => db.Users.Where(u => EF.Functions.Like(u.Email!, Pattern(prefix))).Select(u => u.Id).ToListAsync());
        var posts = await Db(db => db.Posts.Where(p => ids.Contains(p.AuthorId)).Select(p => new
        {
            p.Id, p.Status, p.CommentCount, p.LikeCount,
            Comments = db.PostComments.Count(c => c.PostId == p.Id),
            LikeRows = db.PostLikes.Count(l => l.PostId == p.Id),
            AuthorIsMember = db.CommunityMemberships.Any(m => m.UserId == p.AuthorId && m.CommunityId == p.CommunityId && m.LeftAt == null),
            CommentersAreMembers = db.PostComments.Where(c => c.PostId == p.Id)
                .All(c => db.CommunityMemberships.Any(m => m.UserId == c.AuthorId && m.CommunityId == p.CommunityId)),
            LikersAreMembers = db.PostLikes.Where(l => l.PostId == p.Id)
                .All(l => db.CommunityMemberships.Any(m => m.UserId == l.UserId && m.CommunityId == p.CommunityId)),
        }).ToListAsync());

        Assert.Equal(Posts, posts.Count);
        Assert.All(posts, p =>
        {
            Assert.Equal(ContentStatus.Published, p.Status);
            Assert.Equal(p.Comments, p.CommentCount);
            Assert.Equal(p.LikeRows, p.LikeCount);
            Assert.True(p.AuthorIsMember);
            Assert.True(p.CommentersAreMembers);
            Assert.True(p.LikersAreMembers);
        });
        Assert.Equal(Comments, posts.Sum(p => p.Comments));
        Assert.Equal(Likes, posts.Sum(p => p.LikeRows));
        // Uneven: the busiest post has far more comments than the typical one.
        var counts = posts.Select(p => p.Comments).Order().ToList();
        Assert.True(counts[^1] >= 5 * Math.Max(1, counts[counts.Count / 2]), $"busiest {counts[^1]}, median {counts[counts.Count / 2]}");

        var memberships = await Db(db => db.CommunityMemberships.Where(m => ids.Contains(m.UserId))
            .GroupBy(m => m.UserId).Select(g => g.Count()).ToListAsync());
        Assert.Equal(Users, memberships.Count);
        Assert.All(memberships, n => Assert.InRange(n, 2, 5));
        Assert.Equal(r.Memberships, memberships.Sum());
    }

    [Fact]
    public async Task A_seeded_account_signs_in_with_the_load_test_password()
    {
        var prefix = NewPrefix();
        await SeedAsync(prefix);
        var client = factory.CreateApiClient();

        var res = await client.LoginAsync(LoadDataSeeder.EmailFor(prefix, 1), LoadDataSeeder.Password, cookies: true);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/users/me")).StatusCode);
    }

    [Fact]
    public async Task Running_it_again_adds_nothing()
    {
        var prefix = NewPrefix();
        await SeedAsync(prefix);
        var before = await Db(db => db.Users.CountAsync(u => EF.Functions.Like(u.Email!, Pattern(prefix))));

        var again = await SeedAsync(prefix);

        Assert.True(again.AlreadySeeded);
        Assert.Equal(before, await Db(db => db.Users.CountAsync(u => EF.Functions.Like(u.Email!, Pattern(prefix)))));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Test")]
    public async Task Refuses_outside_Staging_and_Development_and_writes_nothing(string environment)
    {
        var prefix = NewPrefix();

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => SeedAsync(prefix, environment));

        Assert.Contains(environment, e.Message);
        Assert.Equal(0, await Db(db => db.Users.CountAsync(u => EF.Functions.Like(u.Email!, Pattern(prefix)))));
    }

    [Fact]
    public async Task Runs_in_Development_too()
    {
        var r = await SeedAsync(NewPrefix(), "Development");
        Assert.Equal(Users, r.Users);
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Api";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
