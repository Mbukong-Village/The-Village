using System.Text.Json;
using Api.Cohorts;
using Api.Data;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

// POST /communities/{id}/join and /leave (SPEC.md Sprint 3, Stories 22–24), and how they sit with
// the daily job. Topic communities are made per test so member counts are exact.
[Collection("api")]
public class CommunityMembershipTests(ApiFactory factory)
{
    private const string Communities = "/api/v1/communities";

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task<Guid> UserIdAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/users/me")).JsonAsync()).GetProperty("id").GetGuid();

    private Task<Guid> AddTopicAsync(bool archived = false) => WithDbAsync(async db =>
    {
        var c = new Community
        {
            Id = Guid.NewGuid(), Name = $"Test topic {Guid.NewGuid():N}", Kind = CommunityKind.Topic, IsActive = true,
            ArchivedAt = archived ? DateTimeOffset.UtcNow : null, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Communities.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    });

    private Task<Guid> MonthlyIdAsync(string key) =>
        WithDbAsync(db => db.Communities.Where(c => c.Key == key).Select(c => c.Id).SingleAsync());

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path)
    {
        var res = await client.PostAsync($"{Communities}{path}", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.JsonAsync();
    }

    private static string Status(JsonElement view) => view.GetProperty("myStatus").GetString()!;
    private static int Count(JsonElement view) => view.GetProperty("memberCount").GetInt32();

    private async Task<HttpClient> ParentAsync(int? childMonthsOld = null)
    {
        var client = await factory.CookieClientAsync(await factory.CreateUserAsync());
        if (childMonthsOld is { } m) await client.AddChildIdAsync("Bean", m);
        return client;
    }

    [Fact]
    public async Task JoiningATopic_IsInstant_AndJoiningTwiceChangesNothing()
    {
        var topic = await AddTopicAsync();
        var (a, b) = (await ParentAsync(), await ParentAsync());

        var first = await PostOkAsync(a, $"/{topic}/join");
        var again = await PostOkAsync(a, $"/{topic}/join");
        var other = await PostOkAsync(b, $"/{topic}/join");

        Assert.Equal(("member", 1), (Status(first), Count(first)));
        Assert.Equal(("member", 1), (Status(again), Count(again)));
        Assert.Equal(("member", 2), (Status(other), Count(other)));
    }

    [Fact]
    public async Task LeavingATopic_EndsIt_AndTheMemberCanRejoinAnyTime()
    {
        var topic = await AddTopicAsync();
        var parent = await ParentAsync();
        var userId = await UserIdAsync(parent);
        await PostOkAsync(parent, $"/{topic}/join");

        var left = await PostOkAsync(parent, $"/{topic}/leave");
        var leftAgain = await PostOkAsync(parent, $"/{topic}/leave");
        var back = await PostOkAsync(parent, $"/{topic}/join");

        Assert.Equal(("canJoin", 0), (Status(left), Count(left)));
        Assert.Equal(("canJoin", 0), (Status(leftAgain), Count(leftAgain)));
        Assert.Equal(("member", 1), (Status(back), Count(back)));
        var row = await WithDbAsync(db => db.CommunityMemberships.SingleAsync(m => m.UserId == userId && m.CommunityId == topic));
        Assert.Null(row.LeftAt);
        Assert.False(row.OptedOut);
        Assert.Equal(MembershipSource.Joined, row.Source);
        // Topic changes are not Monthly moves.
        Assert.Equal(0, await WithDbAsync(db => db.CohortMoveEvents.CountAsync(e => e.UserId == userId &&
            (e.FromCommunityId == topic || e.ToCommunityId == topic))));
    }

    [Fact]
    public async Task ArchivedCommunities_CannotBeJoined()
    {
        var topic = await AddTopicAsync(archived: true);
        var parent = await ParentAsync();

        var res = await parent.PostAsync($"{Communities}/{topic}/join", null);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal("community_not_found", (await res.JsonAsync()).GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("Mentor")]
    [InlineData("Specialist")]
    public async Task MentorsAndSpecialists_CanJoinTopics_ButMonthlyCommunitiesAreNotTheirs(string role)
    {
        var member = await factory.CookieClientAsync(await factory.ApprovedAsync(role));

        var topic = await PostOkAsync(member, $"/{await AddTopicAsync()}/join");
        var monthly = await member.PostAsync($"{Communities}/{await MonthlyIdAsync("month-7")}/join", null);

        Assert.Equal("member", Status(topic));
        Assert.Equal(HttpStatusCode.NotFound, monthly.StatusCode);
    }

    [Fact]
    public async Task JoinAndLeave_AreRateLimitedPerUser()
    {
        await using var app = factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:MembershipChangesPerMinute", "3"));
        var topic = await AddTopicAsync();
        var (a, b) = (await LoginAsync(app, await factory.CreateUserAsync()), await LoginAsync(app, await factory.CreateUserAsync()));

        var codes = new List<HttpStatusCode>();
        foreach (var action in new[] { "join", "leave", "join", "leave" })
            codes.Add((await a.PostAsync($"{Communities}/{topic}/{action}", null)).StatusCode);
        var other = await b.PostAsync($"{Communities}/{topic}/join", null);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], codes);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);   // someone else on the same IP is not affected
    }

    [Fact]
    public async Task LeavingMonthly_OptsOut_SoTheDailyJobDoesNotAddTheParentBack_UntilTheyRejoin()
    {
        var parent = await ParentAsync(childMonthsOld: 7);
        var userId = await UserIdAsync(parent);
        var month7 = await MonthlyIdAsync("month-7");

        var left = await PostOkAsync(parent, $"/{month7}/leave");
        await factory.Services.GetRequiredService<ICohortReconcileJob>().RunAsync();
        var afterJob = await (await parent.GetAsync($"{Communities}/{month7}")).JsonAsync();

        Assert.Equal("optedOut", Status(left));
        Assert.Equal("optedOut", Status(afterJob));
        var groups = await (await parent.GetAsync("/api/v1/family/groups")).JsonAsync();
        Assert.Empty(groups.GetProperty("groups").EnumerateArray());
        var leave = groups.GetProperty("recentMoves")[0];
        Assert.Equal(("Month 7", JsonValueKind.Null), (leave.GetProperty("from").GetString(), leave.GetProperty("to").ValueKind));

        var back = await PostOkAsync(parent, $"/{month7}/join");
        await factory.Services.GetRequiredService<ICohortReconcileJob>().RunAsync();

        Assert.Equal("member", Status(back));
        var row = await WithDbAsync(db => db.CommunityMemberships.SingleAsync(m => m.UserId == userId && m.CommunityId == month7));
        Assert.Null(row.LeftAt);
        Assert.False(row.OptedOut);
        var rejoin = (await (await parent.GetAsync("/api/v1/family/groups")).JsonAsync()).GetProperty("recentMoves")[0];
        Assert.Equal((JsonValueKind.Null, "Month 7"), (rejoin.GetProperty("from").ValueKind, rejoin.GetProperty("to").GetString()));
    }

    [Fact]
    public async Task JoiningAMonthlyCommunityForAnotherAge_IsRefused()
    {
        var parent = await ParentAsync(childMonthsOld: 7);

        var res = await parent.PostAsync($"{Communities}/{await MonthlyIdAsync("month-8")}/join", null);

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("age_mismatch", (await res.JsonAsync()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task WhenAMonthPasses_TopicMembershipsStay_AndAnOptOutDoesNotFollowTheChild()
    {
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
        }));
        var email = await factory.CreateUserAsync();
        var parent = await LoginAsync(app, email);
        await parent.AddChildIdAsync("Bean", monthsOld: 7);
        var topic = await AddTopicAsync();
        await PostOkAsync(parent, $"/{topic}/join");
        await PostOkAsync(parent, $"/{await MonthlyIdAsync("month-7")}/leave");

        clock.AdvanceMonths(1);
        var result = await app.Services.GetRequiredService<ICohortReconcileJob>().RunAsync();

        Assert.Equal(0, result.Failed);
        parent = await LoginAsync(app, email);
        Assert.Equal("member", Status(await (await parent.GetAsync($"{Communities}/{topic}")).JsonAsync()));
        // Opting out of Month 7 was about Month 7: the child's next month is joined as usual.
        Assert.Equal("member", Status(await (await parent.GetAsync($"{Communities}/{await MonthlyIdAsync("month-8")}")).JsonAsync()));
        Assert.Equal("notEligible", Status(await (await parent.GetAsync($"{Communities}/{await MonthlyIdAsync("month-7")}")).JsonAsync()));
    }

    [Fact]
    public async Task ManyJoinsAtOnce_LeaveOneMembership()
    {
        var topic = await AddTopicAsync();
        var parent = await ParentAsync();
        var userId = await UserIdAsync(parent);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => parent.PostAsync($"{Communities}/{topic}/join", null)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await WithDbAsync(db => db.CommunityMemberships.CountAsync(m => m.UserId == userId && m.CommunityId == topic)));
    }

    [Theory]
    [InlineData("join")]
    [InlineData("leave")]
    public async Task UnknownCommunities_AreNotFound_AndSignedOutCallersRefused(string action)
    {
        var parent = await ParentAsync();

        var unknown = await parent.PostAsync($"{Communities}/{Guid.NewGuid()}/{action}", null);
        var signedOut = await factory.CreateApiClient().PostAsync($"{Communities}/{await AddTopicAsync()}/{action}", null);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("community_not_found", (await unknown.JsonAsync()).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
    }

    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> app, string email)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false,
        });
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        return client;
    }
}
