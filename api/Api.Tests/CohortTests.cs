using System.Net.Http.Json;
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
using static Api.Tests.Infrastructure.TestFamily;

namespace Api.Tests;

[Collection("api")]
public class CohortTests(ApiFactory factory)
{
    private const string Groups = "/api/v1/family/groups";
    private const string Reconcile = "/api/v1/admin/cohorts/reconcile";

    private static HttpClient Client(WebApplicationFactory<Program> app) =>
        app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false,
        });

    private static async Task<HttpClient> LoginAsync(WebApplicationFactory<Program> app, string email)
    {
        var client = Client(app);
        (await client.LoginAsync(email, cookies: true)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<string[]> GroupNamesAsync(HttpClient client) =>
        (await (await client.GetAsync(Groups)).JsonAsync()).GetProperty("groups").EnumerateArray()
            .Select(g => g.GetProperty("name").GetString()!).ToArray();

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<Guid> UserIdAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/users/me")).JsonAsync()).GetProperty("id").GetGuid();

    [Fact]
    public async Task WhenAMonthPasses_TheDailyJobMovesTheParentFromMonth6ToMonth7()
    {
        var clock = new FakeClock(DateTimeOffset.UtcNow);
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
        }));
        var email = await factory.CreateUserAsync("Parent");
        var parent = await LoginAsync(app, email);
        await parent.AddChildIdAsync("Six", monthsOld: 6);
        Assert.Equal(["Month 6"], await GroupNamesAsync(parent));

        clock.AdvanceMonths(1);
        var result = await app.Services.GetRequiredService<ICohortReconcileJob>().RunAsync();

        Assert.Equal(0, result.Failed);
        Assert.True(result.Moves >= 1);
        parent = await LoginAsync(app, email); // the old session expired during the month
        var body = await (await parent.GetAsync(Groups)).JsonAsync();
        Assert.Equal(["Month 7"], body.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
        var move = body.GetProperty("recentMoves")[0];
        Assert.Equal("Month 6", move.GetProperty("from").GetString());
        Assert.Equal("Month 7", move.GetProperty("to").GetString());
        Assert.Equal(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).ToString("yyyy-MM-dd"), move.GetProperty("movedOn").GetString());
    }

    [Fact]
    public async Task TwoCopiesRunningAtOnce_LeaveOneMembershipAndNoDuplicateEvents()
    {
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));
        var userId = await UserIdAsync(parent);
        await parent.AddChildIdAsync("Racer", monthsOld: 6);       // joins Month 6 (one event)
        await WithDbAsync(db => db.CommunityMemberships.Where(m => m.UserId == userId).ExecuteDeleteAsync());

        var job = factory.Services.GetRequiredService<ICohortReconcileJob>();
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => job.RunAsync()));

        Assert.All(results, r => Assert.Equal(0, r.Failed));
        var rows = await WithDbAsync(db => db.CommunityMemberships.Where(m => m.UserId == userId)
            .Select(m => new { m.Community.Name, m.LeftAt }).ToListAsync());
        var only = Assert.Single(rows);
        Assert.Equal("Month 6", only.Name);
        Assert.Null(only.LeftAt);
        // The original join plus exactly one re-join, however many copies ran.
        Assert.Equal(2, await WithDbAsync(db => db.CohortMoveEvents.CountAsync(e => e.UserId == userId)));
    }

    [Fact]
    public async Task RemovingAChild_EndsTheMembershipsItCaused()
    {
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));
        await parent.AddChildIdAsync("Stays", monthsOld: 4);
        var leaving = await parent.AddChildIdAsync("Leaves", monthsOld: 50);
        Assert.Equal(["Month 4", "3–5 years"], await GroupNamesAsync(parent));

        await parent.DeleteAsync($"{Children}/{leaving}");

        var body = await (await parent.GetAsync(Groups)).JsonAsync();
        Assert.Equal(["Month 4"], body.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
        var leave = body.GetProperty("recentMoves")[0];
        Assert.Equal("3–5 years", leave.GetProperty("from").GetString());
        Assert.Equal(JsonValueKind.Null, leave.GetProperty("to").ValueKind);
    }

    [Fact]
    public async Task TwoChildrenOfTheSameAge_GiveOneGroup()
    {
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));
        await parent.AddChildIdAsync("Twin A", monthsOld: 9);
        await parent.AddChildIdAsync("Twin B", monthsOld: 9);

        Assert.Equal(["Month 9"], await GroupNamesAsync(parent));
    }

    [Fact]
    public async Task EditingBackAndForthOnTheSameDay_KeepsWorking()
    {
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));
        var id = await parent.AddChildIdAsync("Fixer", monthsOld: 6);

        foreach (var months in new[] { 9, 6, 9, 6, 9 })
        {
            var (y, m) = MonthsAgo(months);
            var res = await parent.PutAsJsonAsync($"{Children}/{id}", new { nickname = "Fixer", birthYear = y, birthMonth = m });
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        Assert.Equal(["Month 9"], await GroupNamesAsync(parent));
    }

    [Fact]
    public async Task OptedOutParent_IsNotAddedBack()
    {
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));
        var userId = await UserIdAsync(parent);
        await parent.AddChildIdAsync("Kid", monthsOld: 8);
        await WithDbAsync(db => db.CommunityMemberships.Where(m => m.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.OptedOut, true).SetProperty(m => m.LeftAt, DateTimeOffset.UtcNow)));

        await factory.Services.GetRequiredService<ICohortReconcileJob>().RunAsync();

        Assert.Empty(await GroupNamesAsync(parent));
    }

    [Fact]
    public async Task GroupsEndpoint_NeverReturnsOtherMembersOrChildDetails()
    {
        var parentAEmail = await factory.CreateUserAsync("Parent");
        var parentBEmail = await factory.CreateUserAsync("Parent");
        var parentA = await factory.CookieClientAsync(parentAEmail);
        var parentB = await factory.CookieClientAsync(parentBEmail);
        var secret = $"Secret{Guid.NewGuid():N}";
        var childId = await parentA.AddChildIdAsync(secret, monthsOld: 12);
        await parentB.AddChildIdAsync("B kid", monthsOld: 12);                    // same community
        var parentBId = await UserIdAsync(parentB);

        var raw = await (await parentA.GetAsync(Groups)).Content.ReadAsStringAsync();

        foreach (var leak in new[] { secret, childId, parentBEmail, parentBId.ToString(), "B kid", "birth", "nickname", "member" })
            Assert.DoesNotContain(leak, raw, StringComparison.OrdinalIgnoreCase);
        var allowed = new HashSet<string> { "groups", "recentMoves", "id", "name", "kind", "joinedAt", "from", "to", "movedOn" };
        Assert.All(PropertyNames(JsonDocument.Parse(raw).RootElement), p => Assert.Contains(p, allowed));

        static IEnumerable<string> PropertyNames(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Object => e.EnumerateObject().SelectMany(p => PropertyNames(p.Value).Prepend(p.Name)),
            JsonValueKind.Array => e.EnumerateArray().SelectMany(PropertyNames),
            _ => [],
        };
    }

    [Fact]
    public async Task ReconcileEndpoint_IsAdminOnlyAndReturnsCountsOnly()
    {
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));

        var res = await admin.PostAsync(Reconcile, null);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.JsonAsync();
        Assert.Equal(["families", "moves", "failed"], body.EnumerateObject().Select(p => p.Name));
        Assert.True(body.GetProperty("families").GetInt32() >= 1);
        Assert.Equal(HttpStatusCode.Forbidden, (await parent.PostAsync(Reconcile, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().PostAsync(Reconcile, null)).StatusCode);
    }

    [Fact]
    public async Task GroupsEndpoint_IsParentOnly()
    {
        var mentor = await factory.CookieClientAsync(await factory.CreateUserAsync("Mentor"));

        Assert.Equal(HttpStatusCode.Forbidden, (await mentor.GetAsync(Groups)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().GetAsync(Groups)).StatusCode);
    }

    [Theory]
    [InlineData("2026-06-15T01:59:00Z", "2026-06-15T02:00:00Z")]
    [InlineData("2026-06-15T02:00:00Z", "2026-06-16T02:00:00Z")]
    [InlineData("2026-06-30T23:00:00Z", "2026-07-01T02:00:00Z")]
    [InlineData("2026-06-15T03:30:00+05:00", "2026-06-15T02:00:00Z")]   // = 22:30 UTC on 14 June
    public void Scheduler_NextRunIsTheNext0200Utc(string now, string expected)
    {
        var next = CohortScheduler.NextRun(DateTimeOffset.Parse(now), new TimeOnly(2, 0));

        Assert.Equal(DateTimeOffset.Parse(expected), next);
    }
}
