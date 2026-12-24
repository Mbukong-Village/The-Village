using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Audit;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

// Admin actions are recorded in audit_log with who, what, to what and when, never personal details.
[Collection("api")]
public class AuditLogTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);

    private Task<List<AuditEntry>> EntriesForAsync(Guid targetId) =>
        t.Db(db => db.AuditLog.AsNoTracking().Where(a => a.TargetId == targetId).OrderBy(a => a.CreatedAt).ToListAsync());

    private static string[] Strings(JsonElement details, string name) =>
        details.GetProperty(name).EnumerateArray().Select(x => x.GetString()!).ToArray();

    [Fact]
    public async Task RoleChanges_AreAudited_WithTheAdmin_TheUser_AndTheRoles_ButNoEmail()
    {
        var adminEmail = await factory.AdminEmailAsync();
        var admin = await factory.CookieClientAsync(adminEmail);
        var adminId = await t.IdOfAsync(adminEmail);
        var email = await factory.CreateUserAsync("Specialist"); // a pending Specialist request
        var id = await t.IdOfAsync(email);

        (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Parent", "Specialist" })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Parent" })).EnsureSuccessStatusCode();

        var entries = await EntriesForAsync(id);
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e =>
        {
            Assert.Equal(AuditActions.UserRolesChanged, e.Action);
            Assert.Equal(adminId, e.ActorId);
            Assert.Equal("user", e.TargetType);
            Assert.DoesNotContain("@", e.Details);
        });
        var first = JsonDocument.Parse(entries[0].Details).RootElement;
        Assert.Equal(["Parent", "Specialist"], Strings(first, "added"));
        Assert.Empty(Strings(first, "removed"));
        Assert.Equal(1, first.GetProperty("approvedRequests").GetInt32());
        var second = JsonDocument.Parse(entries[1].Details).RootElement;
        Assert.Empty(Strings(second, "added"));
        Assert.Equal(["Specialist"], Strings(second, "removed"));
    }

    [Fact]
    public async Task NoEntry_WhenNothingChanges_OrTheChangeIsRefused()
    {
        var admin = await factory.CookieClientAsync(await factory.AdminEmailAsync());
        var email = await factory.CreateUserAsync("Parent");
        var id = await t.IdOfAsync(email);

        (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Parent" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Wizard" })).StatusCode);
        var parent = await factory.CookieClientAsync(email);
        Assert.Equal(HttpStatusCode.Forbidden, (await parent.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Moderator" })).StatusCode);

        Assert.Empty(await EntriesForAsync(id));
    }

    [Fact]
    public async Task ManualReconcile_IsAudited_WithItsCounts()
    {
        var adminEmail = await factory.AdminEmailAsync();
        var admin = await factory.CookieClientAsync(adminEmail);
        var adminId = await t.IdOfAsync(adminEmail);
        var before = await t.Db(db => db.AuditLog.CountAsync(a => a.Action == AuditActions.CohortsReconcileRun));

        var res = await admin.PostAsync("/api/v1/admin/cohorts/reconcile", null);
        res.EnsureSuccessStatusCode();
        var counts = await res.JsonAsync();

        var entry = await t.Db(db => db.AuditLog.AsNoTracking().Where(a => a.Action == AuditActions.CohortsReconcileRun)
            .OrderByDescending(a => a.CreatedAt).FirstAsync());
        Assert.Equal(before + 1, await t.Db(db => db.AuditLog.CountAsync(a => a.Action == AuditActions.CohortsReconcileRun)));
        Assert.Equal(adminId, entry.ActorId);
        Assert.Null(entry.TargetId);
        var details = JsonDocument.Parse(entry.Details).RootElement;
        Assert.Equal(counts.GetProperty("families").GetInt32(), details.GetProperty("families").GetInt32());
        Assert.Equal(counts.GetProperty("moves").GetInt32(), details.GetProperty("moves").GetInt32());
        Assert.Equal(counts.GetProperty("failed").GetInt32(), details.GetProperty("failed").GetInt32());
    }

    [Fact]
    public async Task Entries_OutliveTheActorsAccount()
    {
        var actorId = await t.IdOfAsync(await factory.CreateUserAsync("Parent"));
        var targetId = Guid.NewGuid();
        await t.Db(async db =>
        {
            new AuditLog(db, TimeProvider.System).Record(actorId, "test.action", "thing", targetId, new { n = 1 });
            await db.SaveChangesAsync();
        });

        await t.Db(db => db.Users.Where(u => u.Id == actorId).ExecuteDeleteAsync());

        var entry = Assert.Single(await EntriesForAsync(targetId));
        Assert.Null(entry.ActorId);
        Assert.Equal("""{"n":1}""", entry.Details.Replace(" ", ""));
    }
}
