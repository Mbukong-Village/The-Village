using System.Net.Http.Json;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// GET /users?q=&status=: an Admin finds people by part of their email or display name, and by status.
[Collection("api")]
public class AdminUserSearchTests(ApiFactory factory)
{
    private async Task<HttpClient> AdminAsync() => await factory.CookieClientAsync(await factory.AdminEmailAsync());

    private async Task<List<string>> EmailsAsync(HttpClient admin, string query)
    {
        var res = await admin.GetAsync($"/api/v1/users?pageSize=100&{query}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.JsonAsync()).GetProperty("items").EnumerateArray().Select(u => u.GetProperty("email").GetString()!).ToList();
    }

    private async Task SetAsync(string email, Action<User, Profile?> change)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Api.Data.AppDbContext>();
        var user = await db.Users.Include(u => u.Profile).SingleAsync(u => u.Email == email);
        change(user, user.Profile);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task FindsByPartOfTheEmail_IgnoringCase_AndCountsOnlyMatches()
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        var first = await factory.CreateUserAsync("Parent", email: $"Find.{tag}.one@village.test");
        var second = await factory.CreateUserAsync("Parent", email: $"find.{tag}.two@village.test");
        await factory.CreateUserAsync("Parent");
        var admin = await AdminAsync();

        Assert.Equal([first, second], await EmailsAsync(admin, $"q=FIND.{tag.ToUpperInvariant()}"));
        var page = await (await admin.GetAsync($"/api/v1/users?q={tag}&pageSize=1")).JsonAsync();
        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.Equal(1, page.GetProperty("items").GetArrayLength());
        Assert.Empty(await EmailsAsync(admin, $"q=nobody-{tag}"));
    }

    [Fact]
    public async Task FindsByPartOfTheDisplayName()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var email = await factory.CreateUserAsync("Parent");
        await SetAsync(email, (_, p) => p!.DisplayName = $"Dana {tag} Okafor");

        Assert.Equal([email], await EmailsAsync(await AdminAsync(), $"q={tag.ToUpperInvariant()}%20okafor"));
    }

    [Fact]
    public async Task FiltersByStatus_AlongsideTheSearch()
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        var active = await factory.CreateUserAsync("Parent", email: $"status.{tag}.a@village.test");
        var suspended = await factory.CreateUserAsync("Parent", email: $"status.{tag}.s@village.test");
        await SetAsync(suspended, (u, _) => u.Status = UserStatus.Suspended);
        var admin = await AdminAsync();

        Assert.Equal([suspended], await EmailsAsync(admin, $"q={tag}&status=Suspended"));
        Assert.Equal([active], await EmailsAsync(admin, $"q={tag}&status=active"));
        Assert.Equal([active, suspended], await EmailsAsync(admin, $"q={tag}"));
    }

    [Fact]
    public async Task ASearchIsPlainText_NotAPattern()
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        await factory.CreateUserAsync("Parent", email: $"plain.{tag}@village.test");
        var admin = await AdminAsync();

        Assert.Empty(await EmailsAsync(admin, $"q=plain%25{tag}"));
        Assert.Empty(await EmailsAsync(admin, $"q=plain_{tag}"));
    }

    [Theory]
    [InlineData("status=banned")]
    [InlineData("status=2")]
    public async Task AnUnknownStatus_Is400(string query)
    {
        var res = await (await AdminAsync()).GetAsync($"/api/v1/users?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task ATooLongSearch_Is400_AndParentsStillCantSearch()
    {
        var admin = await AdminAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/api/v1/users?q={new string('a', 201)}")).StatusCode);

        var parent = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));
        Assert.Equal(HttpStatusCode.Forbidden, (await parent.GetAsync("/api/v1/users?q=a")).StatusCode);
    }
}
