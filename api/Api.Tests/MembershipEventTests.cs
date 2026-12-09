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

// community_membership_events: one row for every join and leave, manual or automatic, and none
// for requests that change nothing.
[Collection("api")]
public class MembershipEventTests(ApiFactory factory)
{
    private const string Communities = "/api/v1/communities";

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task<Guid> UserIdAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/users/me")).JsonAsync()).GetProperty("id").GetGuid();

    private Task<Guid> MonthlyIdAsync(string key) =>
        WithDbAsync(db => db.Communities.Where(c => c.Key == key).Select(c => c.Id).SingleAsync());

    private Task<Guid> AddTopicAsync() => WithDbAsync(async db =>
    {
        var c = new Community
        {
            Id = Guid.NewGuid(), Name = $"Test topic {Guid.NewGuid():N}", Kind = CommunityKind.Topic, IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Communities.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    });

    // (community, type, cause) in the order they happened.
    private async Task<List<(Guid, MembershipEventType, MembershipEventCause)>> EventsAsync(Guid userId)
    {
        var rows = await WithDbAsync(db => db.CommunityMembershipEvents.AsNoTracking().Where(e => e.UserId == userId).ToListAsync());
        // A move's leave and join share a time: order by type then, so Joined comes first.
        return rows.OrderBy(e => e.OccurredAt).ThenBy(e => e.Type)
            .Select(e => (e.CommunityId, e.Type, e.Cause)).ToList();
    }

    private static async Task PostAsync(HttpClient client, string path, HttpStatusCode expected = HttpStatusCode.OK) =>
        Assert.Equal(expected, (await client.PostAsync($"{Communities}{path}", null)).StatusCode);

    [Fact]
    public async Task TopicJoinsAndLeaves_AreRecorded_AndRepeatsAreNot()
    {
        var topic = await AddTopicAsync();
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync());
        var userId = await UserIdAsync(parent);

        await PostAsync(parent, $"/{topic}/join");
        await PostAsync(parent, $"/{topic}/join");
        await PostAsync(parent, $"/{topic}/leave");
        await PostAsync(parent, $"/{topic}/leave");

        Assert.Equal(
            [(topic, MembershipEventType.Joined, MembershipEventCause.Manual), (topic, MembershipEventType.Left, MembershipEventCause.Manual)],
            await EventsAsync(userId));
        var e = await WithDbAsync(db => db.CommunityMembershipEvents.FirstAsync(x => x.UserId == userId));
        Assert.True(DateTimeOffset.UtcNow - e.OccurredAt < TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task MonthlyLeaveAndRejoin_AreManual_AndRefusedJoinsLeaveNoTrace()
    {
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync());
        var userId = await UserIdAsync(parent);
        await parent.AddChildIdAsync("Bean", monthsOld: 7);
        var month7 = await MonthlyIdAsync("month-7");

        await PostAsync(parent, $"/{month7}/leave");
        await PostAsync(parent, $"/{month7}/join");
        await PostAsync(parent, $"/{await MonthlyIdAsync("month-8")}/join", HttpStatusCode.Conflict);

        Assert.Equal(
            [
                (month7, MembershipEventType.Joined, MembershipEventCause.Automatic), // adding the child
                (month7, MembershipEventType.Left, MembershipEventCause.Manual),
                (month7, MembershipEventType.Joined, MembershipEventCause.Manual),
            ],
            await EventsAsync(userId));
    }

    [Fact]
    public async Task TheDailyJob_RecordsAMonthlyMoveAsAnAutomaticLeaveAndJoin()
    {
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
        }));
        var email = await factory.CreateUserAsync();
        var parent = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        (await parent.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        var userId = await UserIdAsync(parent);
        await parent.AddChildIdAsync("Bean", monthsOld: 6);

        clock.AdvanceMonths(1);
        Assert.Equal(0, (await app.Services.GetRequiredService<ICohortReconcileJob>().RunAsync()).Failed);

        var (month6, month7) = (await MonthlyIdAsync("month-6"), await MonthlyIdAsync("month-7"));
        Assert.Equal(
            [
                (month6, MembershipEventType.Joined, MembershipEventCause.Automatic),
                (month7, MembershipEventType.Joined, MembershipEventCause.Automatic),
                (month6, MembershipEventType.Left, MembershipEventCause.Automatic),
            ],
            await EventsAsync(userId));
    }

    [Fact]
    public async Task ManyJoinsAtOnce_RecordOneEvent()
    {
        var topic = await AddTopicAsync();
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync());
        var userId = await UserIdAsync(parent);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => parent.PostAsync($"{Communities}/{topic}/join", null)));

        Assert.Single(await EventsAsync(userId));
    }
}
