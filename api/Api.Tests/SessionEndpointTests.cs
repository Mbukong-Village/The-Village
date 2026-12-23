using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Audit;
using Api.Calls;
using Api.Data.Entities;
using Api.Sessions;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Tests;

// Sessions (SPEC.md Sprint 6, "Hosts and sessions"): create, read, list, change and cancel, each with
// its call room on the fake call service.
[Collection("api")]
public class SessionEndpointTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private FakeCallProvider Calls => factory.Services.GetRequiredService<FakeCallProvider>();

    private record Host(HttpClient Client, Guid Id, Guid Community);

    // A Mentor who has joined a Topic community.
    private async Task<Host> HostAsync(string role = Role.Mentor)
    {
        var (id, email) = await t.WriterAccountAsync(role, displayName: "Host Hana");
        var community = await t.TopicAsync();
        await t.JoinAsync(id, community);
        return new Host(await factory.CookieClientAsync(email), id, community);
    }

    private async Task<(HttpClient Client, Guid Id)> MemberAsync(Guid community)
    {
        var (id, email) = await t.WriterAccountAsync();
        await t.JoinAsync(id, community);
        return (await factory.CookieClientAsync(email), id);
    }

    private static object Body(Guid community, string title = "Sleep questions, answered", int minutesAhead = 120,
        int duration = 45, int capacity = 10, string? description = "Bring your questions.") =>
        new { communityId = community, title, description, startsAt = DateTimeOffset.UtcNow.AddMinutes(minutesAhead), durationMinutes = duration, capacity };

    private static async Task<JsonElement> CreateAsync(Host h, int capacity = 10)
    {
        var res = await h.Client.PostAsJsonAsync("/api/v1/sessions", Body(h.Community, capacity: capacity));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return await res.JsonAsync();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage res) => (await res.JsonAsync()).GetProperty("title").GetString();

    private Task<LiveSession> RowAsync(Guid id) => t.Db(db => db.LiveSessions.SingleAsync(s => s.Id == id));

    // ---- Creating ----

    [Fact]
    public async Task AMentor_CreatesASession_WithAnInviteOnlyRoom_ForTheJoinWindow()
    {
        var h = await HostAsync();
        var s = await CreateAsync(h);
        var id = s.GetProperty("id").GetGuid();

        Assert.Equal("Sleep questions, answered", s.GetProperty("title").GetString());
        Assert.Equal("Host Hana", s.GetProperty("hostDisplayName").GetString());
        Assert.True(s.GetProperty("isHost").GetBoolean());
        Assert.Equal(("scheduled", 10, 0), (s.GetProperty("status").GetString(), s.GetProperty("placesLeft").GetInt32(), s.GetProperty("waitlistLength").GetInt32()));
        Assert.False(s.TryGetProperty("acsRoomId", out _));   // the room id goes only to people joining

        var row = await RowAsync(id);
        Assert.True(Calls.RoomExists(row.AcsRoomId!));
        Assert.Equal((row.StartsAt.AddMinutes(-15), row.EndsAt), Calls.RoomTimes(row.AcsRoomId!));
        var entry = await t.Db(db => db.AuditLog.SingleAsync(a => a.TargetId == id && a.Action == AuditActions.SessionCreated));
        Assert.DoesNotContain("Sleep", entry.Details ?? "");
    }

    [Fact]
    public async Task AParentWithTheCreatorBadge_CanHost()
    {
        var h = await HostAsync(Role.Parent);
        await t.Db(async db =>
        {
            var creator = await db.Roles.SingleAsync(r => r.Name == Role.Creator);
            db.UserRoles.Add(new UserRole { UserId = h.Id, RoleId = creator.Id, GrantedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        await CreateAsync(h);
    }

    [Theory]
    [InlineData(Role.Parent)]
    [InlineData(Role.Specialist)]
    public async Task OthersCantHost(string role)
    {
        var h = await HostAsync(role);
        var res = await h.Client.PostAsJsonAsync("/api/v1/sessions", Body(h.Community));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("NotAHost", await CodeAsync(res));
    }

    [Theory]
    [InlineData("", 120, 45, 10, "TitleEmpty")]
    [InlineData("x", 10, 45, 10, "StartTooSoon")]
    [InlineData("x", 91 * 24 * 60, 45, 10, "StartTooFar")]
    [InlineData("x", 120, 10, 10, "DurationInvalid")]
    [InlineData("x", 120, 45, 1, "CapacityInvalid")]
    [InlineData("x", 120, 45, 101, "CapacityInvalid")]
    public async Task BadDetails_AreRefused_AndNoRoomIsMade(string title, int minutesAhead, int duration, int capacity, string code)
    {
        var h = await HostAsync();
        var res = await h.Client.PostAsJsonAsync("/api/v1/sessions", Body(h.Community, title, minutesAhead, duration, capacity));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(code, await CodeAsync(res));
        Assert.False(await t.Db(db => db.LiveSessions.AnyAsync(s => s.HostId == h.Id)));
    }

    [Fact]
    public async Task TheHost_MustBeAMember_OfALiveCommunity()
    {
        var h = await HostAsync();
        var other = await t.TopicAsync();
        Assert.Equal("NotAMember", await CodeAsync(await h.Client.PostAsJsonAsync("/api/v1/sessions", Body(other))));
        Assert.Equal("CommunityNotFound", await CodeAsync(await h.Client.PostAsJsonAsync("/api/v1/sessions", Body(Guid.NewGuid()))));
    }

    [Fact]
    public async Task BlockedWords_AreRefused()
    {
        var h = await HostAsync();
        var res = await h.Client.PostAsJsonAsync("/api/v1/sessions", Body(h.Community, "Crypto giveaway tonight"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal("ContentBlocked", await CodeAsync(res));
    }

    [Fact]
    public async Task WhenTheCallServiceIsDown_NothingIsSaved()
    {
        var h = await HostAsync();
        Calls.FailNext();
        var res = await h.Client.PostAsJsonAsync("/api/v1/sessions", Body(h.Community));
        Assert.Equal(HttpStatusCode.BadGateway, res.StatusCode);
        Assert.Equal("CallServiceUnavailable", await CodeAsync(res));
        Assert.False(await t.Db(db => db.LiveSessions.AnyAsync(s => s.HostId == h.Id)));
    }

    // ---- Reading ----

    [Fact]
    public async Task Members_SeeIt_NonMembersLearnNothing_BlockedPeopleDontSeeIt()
    {
        var h = await HostAsync();
        var id = (await CreateAsync(h)).GetProperty("id").GetGuid();
        var (member, _) = await MemberAsync(h.Community);
        var (outsider, _) = await t.WriterAccountAsync() is var o ? (await factory.CookieClientAsync(o.Email), o.Id) : default;
        var (blocker, blockerId) = await MemberAsync(h.Community);
        await t.Db(async db => { db.UserBlocks.Add(new UserBlock { BlockerId = blockerId, BlockedId = h.Id, CreatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); });

        var seen = await (await member.GetAsync($"/api/v1/sessions/{id}")).JsonAsync();
        Assert.False(seen.GetProperty("isHost").GetBoolean());
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("myStatus").ValueKind);

        var res = await outsider.GetAsync($"/api/v1/sessions/{id}");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("NotAMember", body);
        Assert.DoesNotContain("Sleep", body);

        Assert.Equal(HttpStatusCode.NotFound, (await blocker.GetAsync($"/api/v1/sessions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/v1/sessions/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task ACommunitysList_IsUpcomingSoonestFirst_WithoutCancelledOrBlocked()
    {
        var h = await HostAsync();
        async Task<Guid> At(int minutesAhead) => (await (await h.Client.PostAsJsonAsync("/api/v1/sessions", Body(h.Community, minutesAhead: minutesAhead))).JsonAsync()).GetProperty("id").GetGuid();
        var later = await At(300);
        var soon = await At(60);
        var cancelled = await At(120);
        Assert.Equal(HttpStatusCode.OK, (await h.Client.PostAsync($"/api/v1/sessions/{cancelled}/cancel", null)).StatusCode);
        var (member, memberId) = await MemberAsync(h.Community);

        async Task<List<Guid>> List(HttpClient c) =>
            (await (await c.GetAsync($"/api/v1/communities/{h.Community}/sessions")).JsonAsync()).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        Assert.Equal([soon, later], await List(member));
        Assert.Equal([soon, cancelled, later], await List(h.Client));   // the host still sees their cancelled one

        await t.Db(async db => { db.UserBlocks.Add(new UserBlock { BlockerId = h.Id, BlockedId = memberId, CreatedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); });
        Assert.Empty(await List(member));
        var (outsider, _) = await t.WriterAccountAsync() is var o ? (await factory.CookieClientAsync(o.Email), o.Id) : default;
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"/api/v1/communities/{h.Community}/sessions")).StatusCode);
    }

    // ---- Changing ----

    [Fact]
    public async Task TheHost_ChangesIt_AndAMoveMovesTheRoom()
    {
        var h = await HostAsync();
        var id = (await CreateAsync(h)).GetProperty("id").GetGuid();
        var newStart = DateTimeOffset.UtcNow.AddDays(2);

        var res = await h.Client.PatchAsJsonAsync($"/api/v1/sessions/{id}", new { title = "Naps, answered", startsAt = newStart, durationMinutes = 60, capacity = 20 });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var s = await res.JsonAsync();
        Assert.Equal(("Naps, answered", 60, 20), (s.GetProperty("title").GetString(), s.GetProperty("durationMinutes").GetInt32(), s.GetProperty("capacity").GetInt32()));

        var row = await RowAsync(id);
        Assert.Equal((row.StartsAt.AddMinutes(-15), row.EndsAt), Calls.RoomTimes(row.AcsRoomId!));
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.SessionChanged)));
    }

    [Fact]
    public async Task OnlyTheHost_Changes_AndNotBelowWhoIsRegistered()
    {
        var h = await HostAsync();
        var id = (await CreateAsync(h, capacity: 5)).GetProperty("id").GetGuid();
        var (member, _) = await MemberAsync(h.Community);
        Assert.Equal("NotHost", await CodeAsync(await member.PatchAsJsonAsync($"/api/v1/sessions/{id}", new { capacity = 6 })));

        // Three registered (written directly: registration is built in the next step).
        await t.Db(async db =>
        {
            for (var i = 0; i < 3; i++)
            {
                var userId = await t.WriterAsync();
                db.SessionRegistrations.Add(new SessionRegistration
                {
                    SessionId = id, UserId = userId, Status = RegistrationStatus.Registered,
                    RequestedAt = DateTimeOffset.UtcNow, RegisteredAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
                });
            }
            await db.SaveChangesAsync();
        });
        var res = await h.Client.PatchAsJsonAsync($"/api/v1/sessions/{id}", new { capacity = 2 });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("CapacityBelowRegistered", await CodeAsync(res));
        Assert.Equal(3, (await (await h.Client.PatchAsJsonAsync($"/api/v1/sessions/{id}", new { capacity = 3 })).JsonAsync()).GetProperty("capacity").GetInt32());
        Assert.Equal("NothingToChange", await CodeAsync(await h.Client.PatchAsJsonAsync($"/api/v1/sessions/{id}", new { })));
    }

    [Fact]
    public async Task OnceStarted_ItCantBeChanged_AndOnceEnded_ItCantBeCancelled()
    {
        var h = await HostAsync();
        var id = (await CreateAsync(h)).GetProperty("id").GetGuid();

        // Later, through the service with a moved clock (the call service is shared).
        var clock = new FakeClock(DateTimeOffset.UtcNow.AddMinutes(130));   // 10 minutes in
        var calls = Calls;
        using var later = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<TimeProvider>();
            s.AddSingleton<TimeProvider>(clock);
            s.RemoveAll<FakeCallProvider>();
            s.AddSingleton(calls);
        }));
        async Task<T> Svc<T>(Func<SessionService, Task<T>> work)
        {
            using var scope = later.Services.CreateScope();
            return await work(scope.ServiceProvider.GetRequiredService<SessionService>());
        }

        Assert.Equal("live", (await Svc(x => x.GetAsync(h.Id, id))).Value!.Status);
        Assert.Equal(SessionError.SessionStarted, (await Svc(x => x.ChangeAsync(h.Id, id, new SessionChange(null, null, null, null, 12)))).Error);
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal("ended", (await Svc(x => x.GetAsync(h.Id, id))).Value!.Status);
        Assert.Equal(SessionError.SessionEnded, (await Svc(x => x.CancelAsync(h.Id, id))).Error);
    }

    // ---- Cancelling ----

    [Fact]
    public async Task Cancelling_ClosesTheRoom_OnceOnly_AndModeratorsCanToo()
    {
        var h = await HostAsync();
        var id = (await CreateAsync(h)).GetProperty("id").GetGuid();
        var room = (await RowAsync(id)).AcsRoomId!;
        var (member, _) = await MemberAsync(h.Community);
        Assert.Equal("NotHost", await CodeAsync(await member.PostAsync($"/api/v1/sessions/{id}/cancel", null)));

        var res = await h.Client.PostAsync($"/api/v1/sessions/{id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("cancelled", (await res.JsonAsync()).GetProperty("status").GetString());
        Assert.False(Calls.RoomExists(room));
        Assert.Equal("SessionCancelled", await CodeAsync(await h.Client.PostAsync($"/api/v1/sessions/{id}/cancel", null)));
        Assert.Equal("SessionCancelled", await CodeAsync(await h.Client.PatchAsJsonAsync($"/api/v1/sessions/{id}", new { capacity = 12 })));
        Assert.Equal(1, await t.Db(db => db.AuditLog.CountAsync(a => a.TargetId == id && a.Action == AuditActions.SessionCancelled)));

        // A Moderator who isn't a member can cancel another.
        var second = (await CreateAsync(h)).GetProperty("id").GetGuid();
        var modEmail = await factory.CreateUserAsync(Role.Parent);
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        (await admin.PutAsJsonAsync($"/api/v1/users/{await t.IdOfAsync(modEmail)}/roles", new[] { Role.Moderator })).EnsureSuccessStatusCode();
        var moderator = await factory.CookieClientAsync(modEmail);
        Assert.Equal(HttpStatusCode.OK, (await moderator.PostAsync($"/api/v1/sessions/{second}/cancel", null)).StatusCode);
    }
}
