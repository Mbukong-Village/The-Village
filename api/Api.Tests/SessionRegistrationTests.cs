using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Calls;
using Api.Data.Entities;
using Api.Sessions;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

// Registration, the waitlist and promotion (SPEC.md Sprint 6, "Registration, capacity and the waitlist"),
// including two changes at the same moment.
[Collection("api")]
public class SessionRegistrationTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private record Session(HttpClient Host, Guid HostId, Guid Community, Guid Id);
    private record Member(HttpClient Client, Guid Id);

    private async Task<Session> SessionAsync(int capacity, int minutesAhead = 120)
    {
        var (hostId, email) = await t.WriterAccountAsync(Role.Mentor);
        var community = await t.TopicAsync();
        await t.JoinAsync(hostId, community);
        var host = await factory.CookieClientAsync(email);
        var res = await host.PostAsJsonAsync("/api/v1/sessions", new
        {
            communityId = community, title = "Weaning, step by step", startsAt = DateTimeOffset.UtcNow.AddMinutes(minutesAhead), durationMinutes = 45, capacity,
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return new Session(host, hostId, community, (await res.JsonAsync()).GetProperty("id").GetGuid());
    }

    private async Task<Member> MemberAsync(Session s)
    {
        var (id, email) = await t.WriterAccountAsync();
        await t.JoinAsync(id, s.Community);
        return new Member(await factory.CookieClientAsync(email), id);
    }

    private async Task<List<Member>> MembersAsync(Session s, int n)
    {
        var list = new List<Member>();
        for (var i = 0; i < n; i++) list.Add(await MemberAsync(s));
        return list;
    }

    private static async Task<JsonElement> RegisterAsync(Member m, Session s)
    {
        var res = await m.Client.PostAsync($"/api/v1/sessions/{s.Id}/registration", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.JsonAsync();
    }

    private static async Task LeaveAsync(Member m, Session s) =>
        Assert.Equal(HttpStatusCode.NoContent, (await m.Client.DeleteAsync($"/api/v1/sessions/{s.Id}/registration")).StatusCode);

    private Task<Dictionary<Guid, RegistrationStatus>> StatusesAsync(Session s) =>
        t.Db(db => db.SessionRegistrations.Where(r => r.SessionId == s.Id).ToDictionaryAsync(r => r.UserId, r => r.Status));

    private Task<List<Guid>> PromotedNoticesAsync(Session s) =>
        t.Db(db => db.Notifications.Where(n => n.SessionId == s.Id && n.Kind == NotificationKind.SessionPlaceOpened).Select(n => n.UserId).ToListAsync());

    private static async Task<string?> CodeAsync(HttpResponseMessage res) => (await res.JsonAsync()).GetProperty("title").GetString();

    // ---- Places and the waitlist ----

    [Fact]
    public async Task PlacesFillUp_ThenTheWaitlist_InOrder_AndRegisteringTwiceChangesNothing()
    {
        var s = await SessionAsync(capacity: 2);
        var m = await MembersAsync(s, 4);

        Assert.Equal("registered", (await RegisterAsync(m[0], s)).GetProperty("myStatus").GetString());
        var second = await RegisterAsync(m[1], s);
        Assert.Equal(("registered", 0), (second.GetProperty("myStatus").GetString(), second.GetProperty("placesLeft").GetInt32()));
        var third = await RegisterAsync(m[2], s);
        Assert.Equal(("waitlisted", 1), (third.GetProperty("myStatus").GetString(), third.GetProperty("waitlistPosition").GetInt32()));
        var fourth = await RegisterAsync(m[3], s);
        Assert.Equal(("waitlisted", 2, 2), (fourth.GetProperty("myStatus").GetString(), fourth.GetProperty("waitlistPosition").GetInt32(), fourth.GetProperty("waitlistLength").GetInt32()));

        var again = await RegisterAsync(m[2], s);
        Assert.Equal(("waitlisted", 1), (again.GetProperty("myStatus").GetString(), again.GetProperty("waitlistPosition").GetInt32()));
        Assert.Equal(4, (await StatusesAsync(s)).Count);
    }

    [Fact]
    public async Task Leaving_GivesThePlaceToTheFirstWaiting_AndTellsThem()
    {
        var s = await SessionAsync(capacity: 2);
        var m = await MembersAsync(s, 4);
        foreach (var x in m) await RegisterAsync(x, s);   // m0, m1 registered; m2, m3 waiting

        await LeaveAsync(m[0], s);
        var statuses = await StatusesAsync(s);
        Assert.Equal((RegistrationStatus.Left, RegistrationStatus.Registered, RegistrationStatus.Waitlisted), (statuses[m[0].Id], statuses[m[2].Id], statuses[m[3].Id]));
        Assert.Equal([m[2].Id], await PromotedNoticesAsync(s));
        var notice = await t.Db(db => db.Notifications.SingleAsync(n => n.SessionId == s.Id));
        Assert.True(notice.Email);   // to be emailed too
        Assert.Equal(1, (await (await m[3].Client.GetAsync($"/api/v1/sessions/{s.Id}")).JsonAsync()).GetProperty("waitlistPosition").GetInt32());

        // Leaving the waitlist promotes nobody; leaving when not registered is harmless.
        await LeaveAsync(m[3], s);
        await LeaveAsync(m[3], s);
        Assert.Single(await PromotedNoticesAsync(s));
    }

    [Fact]
    public async Task ComingBack_AfterLeaving_GoesToTheBackOfTheQueue()
    {
        var s = await SessionAsync(capacity: 2);
        var m = await MembersAsync(s, 4);
        foreach (var x in m) await RegisterAsync(x, s);     // m0, m1 registered; m2, m3 waiting
        await LeaveAsync(m[2], s);
        var back = await RegisterAsync(m[2], s);
        Assert.Equal(("waitlisted", 2), (back.GetProperty("myStatus").GetString(), back.GetProperty("waitlistPosition").GetInt32()));
    }

    [Fact]
    public async Task MorePlaces_MoveTheWaitlistUp_AtOnce()
    {
        var s = await SessionAsync(capacity: 2);
        var m = await MembersAsync(s, 5);
        foreach (var x in m) await RegisterAsync(x, s);

        Assert.Equal(HttpStatusCode.OK, (await s.Host.PatchAsJsonAsync($"/api/v1/sessions/{s.Id}", new { capacity = 4 })).StatusCode);
        var statuses = await StatusesAsync(s);
        Assert.Equal(4, statuses.Values.Count(v => v == RegistrationStatus.Registered));
        Assert.Equal(RegistrationStatus.Waitlisted, statuses[m[4].Id]);
        Assert.Equal(new[] { m[2].Id, m[3].Id }.Order(), (await PromotedNoticesAsync(s)).Order());
    }

    // ---- Who can register ----

    [Fact]
    public async Task TheHost_NonMembers_TheRemoved_AndCancelledSessions_AreRefused()
    {
        var s = await SessionAsync(capacity: 3);
        var hostRes = await s.Host.PostAsync($"/api/v1/sessions/{s.Id}/registration", null);
        Assert.Equal(("CannotRegisterOwn", HttpStatusCode.BadRequest), (await CodeAsync(hostRes), hostRes.StatusCode));

        var (outsiderId, outsiderEmail) = await t.WriterAccountAsync();
        var outsider = await factory.CookieClientAsync(outsiderEmail);
        Assert.Equal("NotAMember", await CodeAsync(await outsider.PostAsync($"/api/v1/sessions/{s.Id}/registration", null)));
        Assert.False(await t.Db(db => db.SessionRegistrations.AnyAsync(r => r.UserId == outsiderId)));

        var removed = await MemberAsync(s);
        await RegisterAsync(removed, s);
        await t.Db(db => db.SessionRegistrations.Where(r => r.SessionId == s.Id && r.UserId == removed.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, RegistrationStatus.Removed).SetProperty(r => r.RegisteredAt, (DateTimeOffset?)null)));
        var res = await removed.Client.PostAsync($"/api/v1/sessions/{s.Id}/registration", null);
        Assert.Equal(("RemovedFromSession", HttpStatusCode.Forbidden), (await CodeAsync(res), res.StatusCode));
        await LeaveAsync(removed, s);   // leaving doesn't undo a removal
        Assert.Equal(RegistrationStatus.Removed, (await StatusesAsync(s))[removed.Id]);

        var late = await MemberAsync(s);
        Assert.Equal(HttpStatusCode.OK, (await s.Host.PostAsync($"/api/v1/sessions/{s.Id}/cancel", null)).StatusCode);
        Assert.Equal("SessionCancelled", await CodeAsync(await late.Client.PostAsync($"/api/v1/sessions/{s.Id}/registration", null)));
    }

    [Fact]
    public async Task AfterTheStart_AFreedPlaceStaysEmpty()
    {
        var s = await SessionAsync(capacity: 2);
        var m = await MembersAsync(s, 3);
        foreach (var x in m) await RegisterAsync(x, s);   // m0, m1 registered; m2 waiting

        var clock = new FakeClock(DateTimeOffset.UtcNow.AddMinutes(125));    // 5 minutes in
        var calls = factory.Services.GetRequiredService<FakeCallProvider>();
        using var later = factory.WithWebHostBuilder(b => b.ConfigureServices(x =>
        {
            x.RemoveAll<TimeProvider>();
            x.AddSingleton<TimeProvider>(clock);
            x.RemoveAll<FakeCallProvider>();
            x.AddSingleton(calls);
        }));
        using var scope = later.Services.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<SessionService>().LeaveAsync(m[0].Id, s.Id));

        var statuses = await StatusesAsync(s);
        Assert.Equal((RegistrationStatus.Left, RegistrationStatus.Waitlisted), (statuses[m[0].Id], statuses[m[2].Id]));
        Assert.Empty(await PromotedNoticesAsync(s));
    }

    // ---- At the same moment ----

    [Fact]
    public async Task TwoPeople_AskingForTheLastPlaceAtOnce_GetOnePlaceBetweenThem()
    {
        for (var round = 0; round < 3; round++)
        {
            var s = await SessionAsync(capacity: 2);
            var m = await MembersAsync(s, 3);
            await RegisterAsync(m[0], s);

            var both = await Task.WhenAll(m[1].Client.PostAsync($"/api/v1/sessions/{s.Id}/registration", null),
                                          m[2].Client.PostAsync($"/api/v1/sessions/{s.Id}/registration", null));
            Assert.All(both, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            var statuses = await StatusesAsync(s);
            Assert.Equal(2, statuses.Values.Count(v => v == RegistrationStatus.Registered));
            Assert.Equal(1, statuses.Values.Count(v => v == RegistrationStatus.Waitlisted));
        }
    }

    [Fact]
    public async Task TwoPeople_LeavingAtOnce_PromoteTwoDifferentPeople_InOrder_EachOnce()
    {
        for (var round = 0; round < 3; round++)
        {
            var s = await SessionAsync(capacity: 2);
            var m = await MembersAsync(s, 5);
            foreach (var x in m) await RegisterAsync(x, s);   // m0, m1 registered; m2, m3, m4 waiting

            await Task.WhenAll(LeaveAsync(m[0], s), LeaveAsync(m[1], s));

            var statuses = await StatusesAsync(s);
            Assert.Equal((RegistrationStatus.Registered, RegistrationStatus.Registered, RegistrationStatus.Waitlisted),
                (statuses[m[2].Id], statuses[m[3].Id], statuses[m[4].Id]));
            var notices = await PromotedNoticesAsync(s);
            Assert.Equal(new[] { m[2].Id, m[3].Id }.Order(), notices.Order());
        }
    }
}
