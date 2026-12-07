using System.Net.Http.Json;
using Api.Tests.Infrastructure;

namespace Api.Tests;

// Role-based authorization: the Admin-only user endpoints refuse everyone else.
[Collection("api")]
public class AuthorizationTests(ApiFactory factory)
{
    [Fact]
    public async Task Parent_WithCookie_CannotListUsers()
    {
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));

        var res = await parent.GetAsync("/api/v1/users");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Parent_WithBearerToken_CannotListUsers()
    {
        var (parent, _) = await factory.BearerClientAsync(await factory.CreateUserAsync("Parent"));

        var res = await parent.GetAsync("/api/v1/users");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Parent_CannotViewUserOrChangeRoles()
    {
        var parentEmail = await factory.CreateUserAsync("Parent");
        var parent = await factory.CookieClientAsync(parentEmail);
        var myId = (await (await parent.GetAsync("/api/v1/users/me")).JsonAsync()).GetProperty("id").GetString();

        Assert.Equal(HttpStatusCode.Forbidden, (await parent.GetAsync($"/api/v1/users/{myId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await parent.PutAsJsonAsync($"/api/v1/users/{myId}/roles", new[] { "Moderator" })).StatusCode);
    }

    [Fact]
    public async Task Anonymous_GetsUnauthorized()
    {
        var res = await factory.CreateApiClient().GetAsync("/api/v1/users");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Admin_CanListUsers_AndReplaceRoles_ApprovingRequests()
    {
        var admin = await factory.CookieClientAsync(await AdminEmailAsync());
        var mentorEmail = await factory.CreateUserAsync("Mentor");

        var list = await admin.GetAsync("/api/v1/users?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var total = (await list.JsonAsync()).GetProperty("total").GetInt32();
        var id = await FindIdAsync(admin, mentorEmail, total);

        var res = await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Mentor", "Parent" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var user = await res.JsonAsync();
        Assert.Equal(["Mentor", "Parent"], user.Strings("roles"));
        Assert.Empty(user.Strings("pendingRoles"));
    }

    [Fact]
    public async Task Admin_CannotGrantAdmin()
    {
        var admin = await factory.CookieClientAsync(await AdminEmailAsync());
        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));
        var id = (await (await parent.GetAsync("/api/v1/users/me")).JsonAsync()).GetProperty("id").GetString();

        var res = await admin.PutAsJsonAsync($"/api/v1/users/{id}/roles", new[] { "Admin" });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task ConfiguredAdmin_GetsAdminRole_OnVerification()
    {
        var me = await (await (await factory.CookieClientAsync(await AdminEmailAsync())).GetAsync("/api/v1/users/me")).JsonAsync();

        Assert.Contains("Admin", me.Strings("roles"));
    }

    private static readonly SemaphoreSlim AdminLock = new(1, 1);
    private static bool _adminCreated;

    // The configured admin email is registered once per test run.
    private async Task<string> AdminEmailAsync()
    {
        await AdminLock.WaitAsync();
        try
        {
            if (!_adminCreated)
            {
                await factory.CreateUserAsync("Parent", ApiFactory.AdminEmail);
                _adminCreated = true;
            }
            return ApiFactory.AdminEmail;
        }
        finally { AdminLock.Release(); }
    }

    private static async Task<string> FindIdAsync(HttpClient admin, string email, int total)
    {
        for (var page = 1; (page - 1) * 100 < total; page++)
        {
            var items = (await (await admin.GetAsync($"/api/v1/users?page={page}&pageSize=100")).JsonAsync()).GetProperty("items");
            foreach (var u in items.EnumerateArray())
                if (u.GetProperty("email").GetString() == email) return u.GetProperty("id").GetString()!;
        }
        throw new InvalidOperationException($"{email} not in user list");
    }
}
