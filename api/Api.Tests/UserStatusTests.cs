using System.Net;
using System.Net.Http.Json;
using Api.Accounts;
using Api.Audit;
using Api.Data.Entities;
using Api.Posting;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// PATCH /users/{id}/status (SPEC.md Sprint 1): a Moderator or Admin suspends or lifts a suspension, with a
// reason kept only in the audit log. A suspended person stays signed in and can read, but can't write.
[Collection("api")]
public class UserStatusTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private static string StatusOf(Guid id) => $"/api/v1/users/{id}/status";

    private static Task<HttpResponseMessage> Set(HttpClient staff, Guid id, string? status, string? reason = "Repeated rude comments") =>
        staff.PatchAsJsonAsync(StatusOf(id), new { status, reason });

    private async Task<HttpClient> ModeratorAsync() => await factory.CookieClientAsync(await ModeratorEmailAsync());

    // Moderator isn't offered at sign-up: a Parent whom the Admin makes a Moderator.
    private async Task<string> ModeratorEmailAsync()
    {
        var email = await factory.CreateUserAsync(Role.Parent);
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        (await admin.PutAsJsonAsync($"/api/v1/users/{await t.IdOfAsync(email)}/roles", new[] { Role.Moderator })).EnsureSuccessStatusCode();
        return email;
    }

    private async Task<(Guid Id, HttpClient Client, Guid Community)> MemberAsync()
    {
        var community = await t.TopicAsync();
        var (id, email) = await t.WriterAccountAsync(Role.Parent, "Member");
        await t.JoinAsync(id, community);
        return (id, await factory.CookieClientAsync(email), community);
    }

    private Task<UserStatus> StoredStatus(Guid id) => t.Db(db => db.Users.Where(u => u.Id == id).Select(u => u.Status).SingleAsync());

    private static async Task AssertProblem(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        Assert.Equal(status, res.StatusCode);
        Assert.Equal(code, (await res.JsonAsync()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task AModerator_Suspends_TheyStaySignedInAndCanRead_ButCantPost_UntilLifted()
    {
        var (id, member, community) = await MemberAsync();
        var moderator = await ModeratorAsync();

        var res = await Set(moderator, id, "suspended");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("suspended", (await res.JsonAsync()).GetProperty("status").GetString());
        Assert.Equal(UserStatus.Suspended, await StoredStatus(id));

        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync("/api/v1/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync($"/api/v1/communities/{community}/posts")).StatusCode);
        await AssertProblem(await member.PostAsJsonAsync($"/api/v1/communities/{community}/posts", new { body = "Hello" }),
            HttpStatusCode.Forbidden, "AccountSuspended");

        Assert.Equal(HttpStatusCode.OK, (await Set(moderator, id, "active", "Spoke with them")).StatusCode);
        Assert.Equal(UserStatus.Active, await StoredStatus(id));
        Assert.Equal(HttpStatusCode.Created,
            (await member.PostAsJsonAsync($"/api/v1/communities/{community}/posts", new { body = "Hello again" })).StatusCode);
    }

    [Fact]
    public async Task EachChange_IsAuditedWithTheReason_ButRepeatingOneIsNot()
    {
        var (id, _, _) = await MemberAsync();
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());

        await Set(admin, id, "suspended", "Posted a phone number twice");
        await Set(admin, id, "suspended", "Again");
        await Set(admin, id, "active", "Appeal accepted");

        var entries = await t.Db(db => db.AuditLog.AsNoTracking().Where(a => a.TargetId == id && a.Action.StartsWith("moderation.user."))
            .OrderBy(a => a.CreatedAt).ToListAsync());
        Assert.Equal([AuditActions.UserSuspended, AuditActions.UserSuspensionLifted], entries.Select(e => e.Action));
        Assert.Contains("Posted a phone number twice", entries[0].Details);
        Assert.Contains("Appeal accepted", entries[1].Details);
        Assert.NotNull(entries[0].ActorId);
    }

    [Fact]
    public async Task TheReasonIsNeverInTheResponseOrTheLog()
    {
        var (id, _, _) = await MemberAsync();
        var moderator = await ModeratorAsync();
        const string reason = "Unique reason 7c1f shared only with staff";

        var res = await Set(moderator, id, "suspended", reason);
        Assert.DoesNotContain(reason, await res.Content.ReadAsStringAsync());
        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains(reason));
    }

    [Theory]
    [InlineData("paused", "Because")]
    [InlineData(null, "Because")]
    [InlineData("suspended", "")]
    [InlineData("suspended", "   ")]
    public async Task AStatusAndAReasonAreRequired(string? status, string reason)
    {
        var (id, _, _) = await MemberAsync();
        var res = await Set(await ModeratorAsync(), id, status, reason);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(UserStatus.Active, await StoredStatus(id));
    }

    [Fact]
    public async Task AReasonOver500Characters_IsRefused()
    {
        var (id, _, _) = await MemberAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await Set(await ModeratorAsync(), id, "suspended", new string('x', 501))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Set(await ModeratorAsync(), id, "suspended", new string('x', 500))).StatusCode);
    }

    [Fact]
    public async Task NobodyChangesTheirOwnStatus_AndAdminsCantBeSuspended()
    {
        var moderatorEmail = await ModeratorEmailAsync();
        var moderator = await factory.CookieClientAsync(moderatorEmail);
        await AssertProblem(await Set(moderator, await t.IdOfAsync(moderatorEmail), "suspended"), HttpStatusCode.Forbidden, "CannotChangeOwnStatus");

        var adminEmail = await factory.AdminEmailAsync();
        var adminId = await t.IdOfAsync(adminEmail);
        await AssertProblem(await Set(moderator, adminId, "suspended"), HttpStatusCode.Forbidden, "CannotSuspendAdmin");
        Assert.Equal(UserStatus.Active, await StoredStatus(adminId));
    }

    [Fact]
    public async Task TheSystemAccountsAndUnknownPeople_AreNotFound()
    {
        var moderator = await ModeratorAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await Set(moderator, FormerMember.Id, "suspended")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Set(moderator, TeamAccount.Id, "suspended")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Set(moderator, Guid.NewGuid(), "suspended")).StatusCode);
    }

    [Fact]
    public async Task OnlyModeratorsAndAdmins()
    {
        var (id, _, _) = await MemberAsync();
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync());
        var mentor = await factory.CookieClientAsync(await factory.ApprovedAsync(Role.Mentor));
        Assert.Equal(HttpStatusCode.Forbidden, (await Set(parent, id, "suspended")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Set(mentor, id, "suspended")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Set(factory.CreateApiClient(), id, "suspended")).StatusCode);
        Assert.Equal(UserStatus.Active, await StoredStatus(id));
    }
}
