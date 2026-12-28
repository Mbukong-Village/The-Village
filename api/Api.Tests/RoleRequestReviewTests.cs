using System.Net;
using System.Net.Http.Json;
using Api.Audit;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// An Admin finds role requests waiting (GET /users?requests=pending, pendingRoles on each person), approves
// one by granting the role (PUT /users/{id}/roles) or rejects it with a reason kept only in the audit log.
[Collection("api")]
public class RoleRequestReviewTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private async Task<HttpClient> AdminAsync() => await factory.CookieClientAsync(await factory.AdminEmailAsync());

    private static Task<HttpResponseMessage> Reject(HttpClient client, Guid id, string role, string? reason = "Couldn't confirm the licence") =>
        client.PostAsJsonAsync($"/api/v1/users/{id}/role-requests/{role}/reject", new { reason });

    private static async Task<System.Text.Json.JsonElement?> FindAsync(HttpClient admin, string email, string extra = "")
    {
        var page = await (await admin.GetAsync($"/api/v1/users?pageSize=100&q={Uri.EscapeDataString(email)}{extra}")).JsonAsync();
        foreach (var u in page.GetProperty("items").EnumerateArray())
            if (u.GetProperty("email").GetString() == email) return u;
        return null;
    }

    private Task<RoleRequestStatus> StoredRequest(Guid id) =>
        t.Db(db => db.RoleRequests.Where(r => r.UserId == id).Select(r => r.Status).SingleAsync());

    [Fact]
    public async Task TheList_ShowsPendingRoles_AndFiltersToPeopleWithRequests()
    {
        var specialist = await factory.CreateUserAsync(Role.Specialist);
        var parent = await factory.CreateUserAsync(Role.Parent);
        var admin = await AdminAsync();

        var found = await FindAsync(admin, specialist, "&requests=pending");
        Assert.NotNull(found);
        Assert.Equal([Role.Specialist], found.Value.Strings("pendingRoles"));
        Assert.Empty(found.Value.Strings("roles"));

        Assert.Null(await FindAsync(admin, parent, "&requests=pending"));
        var shown = await FindAsync(admin, parent);
        Assert.Empty(shown!.Value.Strings("pendingRoles"));

        var bad = await admin.GetAsync("/api/v1/users?requests=maybe");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Rejecting_ClosesTheRequest_KeepsTheReasonOnlyInTheAudit()
    {
        var email = await factory.CreateUserAsync(Role.Specialist);
        var id = await t.IdOfAsync(email);
        var admin = await AdminAsync();

        var res = await Reject(admin, id, "specialist");
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Equal(RoleRequestStatus.Rejected, await StoredRequest(id));
        Assert.Null(await FindAsync(admin, email, "&requests=pending"));

        var me = await (await (await factory.CookieClientAsync(email)).GetAsync("/api/v1/users/me")).JsonAsync();
        Assert.Empty(me.Strings("pendingRoles"));
        Assert.Empty(me.Strings("roles"));

        var entry = await t.Db(db => db.AuditLog.SingleAsync(a => a.Action == AuditActions.RoleRequestRejected && a.TargetId == id));
        Assert.Contains("Couldn't confirm the licence", entry.Details);
        Assert.Contains("Specialist", entry.Details);
        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains("Couldn't confirm the licence"));

        // Already decided: nothing pending to reject.
        Assert.Equal(HttpStatusCode.NotFound, (await Reject(admin, id, "Specialist")).StatusCode);
    }

    [Fact]
    public async Task Approving_IsGrantingTheRole()
    {
        var email = await factory.CreateUserAsync(Role.Specialist);
        var id = await t.IdOfAsync(email);
        var admin = await AdminAsync();

        (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { Role.Specialist })).EnsureSuccessStatusCode();

        Assert.Equal(RoleRequestStatus.Approved, await StoredRequest(id));
        var found = await FindAsync(admin, email);
        Assert.Equal([Role.Specialist], found!.Value.Strings("roles"));
        Assert.Empty(found.Value.Strings("pendingRoles"));
    }

    [Fact]
    public async Task ReasonIsRequired_AndUnknownRequestsAre404()
    {
        var email = await factory.CreateUserAsync(Role.Specialist);
        var id = await t.IdOfAsync(email);
        var admin = await AdminAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await Reject(admin, id, Role.Specialist, "  ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reject(admin, id, Role.Specialist, new string('x', 501))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Reject(admin, id, Role.Mentor)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Reject(admin, Guid.NewGuid(), Role.Specialist)).StatusCode);
        Assert.Equal(RoleRequestStatus.Pending, await StoredRequest(id));
    }

    [Fact]
    public async Task OnlyAnAdmin_CanReject()
    {
        var id = await t.IdOfAsync(await factory.CreateUserAsync(Role.Specialist));
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync(Role.Parent));

        Assert.Equal(HttpStatusCode.Forbidden, (await Reject(parent, id, Role.Specialist)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Reject(factory.CreateApiClient(), id, Role.Specialist)).StatusCode);
        Assert.Equal(RoleRequestStatus.Pending, await StoredRequest(id));
    }
}
