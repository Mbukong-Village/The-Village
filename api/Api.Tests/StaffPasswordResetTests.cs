using System.Net;
using System.Net.Http.Json;
using Api.Accounts;
using Api.Audit;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// POST /users/{id}/password-reset: an Admin sends someone the same reset link as "Forgot password". It goes
// only to that person's email, changes nothing until used, is audited, and is limited per person.
[Collection("api")]
public class StaffPasswordResetTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private static string ResetOf(Guid id) => $"/api/v1/users/{id}/password-reset";
    private async Task<HttpClient> AdminAsync() => await factory.CookieClientAsync(await factory.AdminEmailAsync());

    [Fact]
    public async Task TheLinkGoesToThePerson_ChangesNothingUntilUsed_AndWorks()
    {
        var email = await factory.CreateUserAsync();
        var id = await t.IdOfAsync(email);
        var member = await factory.CookieClientAsync(email);

        var res = await (await AdminAsync()).PostAsync(ResetOf(id), null);
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Equal("", await res.Content.ReadAsStringAsync());

        // Still signed in, and the old password still works until the link is used.
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync("/api/v1/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateApiClient().LoginAsync(email)).StatusCode);

        var link = factory.Emails.ResetLinks[email];
        var token = QueryHelpers.ParseQuery(new Uri(link).Query)["token"].ToString();
        var reset = await factory.CreateApiClient().PostAsJsonAsync("/api/v1/auth/reset-password", new { email, token, newPassword = "N3w!passw0rd" });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateApiClient().LoginAsync(email, "N3w!passw0rd")).StatusCode);
    }

    [Fact]
    public async Task ItIsAudited_WithoutTheLink_AndTheLinkIsNeverLogged()
    {
        var email = await factory.CreateUserAsync();
        var id = await t.IdOfAsync(email);
        var adminId = await t.IdOfAsync(await factory.AdminEmailAsync());

        await (await AdminAsync()).PostAsync(ResetOf(id), null);

        var entry = await t.Db(db => db.AuditLog.AsNoTracking().SingleAsync(a => a.TargetId == id && a.Action == AuditActions.PasswordResetSent));
        Assert.Equal(adminId, entry.ActorId);
        var token = QueryHelpers.ParseQuery(new Uri(factory.Emails.ResetLinks[email]).Query)["token"].ToString();
        Assert.DoesNotContain(token, entry.Details);
        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains(token));
    }

    [Fact]
    public async Task AtMostThreeAnHourPerPerson()
    {
        var id = await t.IdOfAsync(await factory.CreateUserAsync());
        var admin = await AdminAsync();
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(ResetOf(id), null)).StatusCode);

        var refused = await admin.PostAsync(ResetOf(id), null);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("TooManyResets", (await refused.JsonAsync()).GetProperty("title").GetString());

        // Someone else is unaffected.
        var other = await t.IdOfAsync(await factory.CreateUserAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(ResetOf(other), null)).StatusCode);
    }

    [Fact]
    public async Task AnUnverifiedEmail_GetsNoLink()
    {
        var email = TestApi.NewEmail("unverified");
        (await factory.CreateApiClient().RegisterAsync(email, "Parent")).EnsureSuccessStatusCode();
        var id = await t.IdOfAsync(email);

        var res = await (await AdminAsync()).PostAsync(ResetOf(id), null);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("EmailNotVerified", (await res.JsonAsync()).GetProperty("title").GetString());
        Assert.False(factory.Emails.ResetLinks.ContainsKey(email));
    }

    [Fact]
    public async Task TheSystemAccountsAndUnknownPeople_AreNotFound()
    {
        var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync(ResetOf(FormerMember.Id), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync(ResetOf(Api.Posting.TeamAccount.Id), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync(ResetOf(Guid.NewGuid()), null)).StatusCode);
    }

    [Fact]
    public async Task OnlyAdmins()
    {
        var email = await factory.CreateUserAsync();
        var id = await t.IdOfAsync(email);

        var moderatorEmail = await factory.CreateUserAsync();
        (await (await AdminAsync()).PutAsJsonAsync($"/api/v1/users/{await t.IdOfAsync(moderatorEmail)}/roles", new[] { Role.Moderator }))
            .EnsureSuccessStatusCode();
        var moderator = await factory.CookieClientAsync(moderatorEmail);
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync());

        Assert.Equal(HttpStatusCode.Forbidden, (await moderator.PostAsync(ResetOf(id), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await parent.PostAsync(ResetOf(id), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().PostAsync(ResetOf(id), null)).StatusCode);
        Assert.False(factory.Emails.ResetLinks.ContainsKey(email));
    }
}
