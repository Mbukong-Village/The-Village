using System.Net.Http.Json;
using System.Text.Json;
using Api.Data;
using Api.Staging;
using Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// `seed-demo`: the demo Admin, creators, Topic videos, and Month 6 with AI-labelled videos.
[Collection("api")]
public class DemoSeederTests(ApiFactory factory)
{
    // Its own Admin email: ApiFactory's Admin is admin@village.test too, with another password.
    private const string DemoAdmin = "demo-admin@village.test";

    private async Task<DemoResult> SeedAsync(WebApplicationFactory<Program> app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
    }

    [Fact]
    public async Task PutsTheAdminInMonth6_WithEightAiLabelledVideosInTheirFeed_AndAddsNothingTheSecondTime()
    {
        await using var app = factory.WithWebHostBuilder(b => b.UseSetting("Demo:AdminEmail", DemoAdmin));
        await SeedAsync(app);
        var again = await SeedAsync(app);
        Assert.True(again.AlreadySeeded);

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var adminId = await db.Users.Where(u => u.NormalizedEmail == DemoAdmin.ToUpperInvariant()).Select(u => u.Id).SingleAsync();
            var inMonth6 = await db.CommunityMemberships.AnyAsync(m => m.UserId == adminId && m.LeftAt == null && m.Community.Key == "month-6");
            Assert.True(inMonth6);
            var month6 = await db.Videos.Where(v => db.Communities.Any(c => c.Id == v.CommunityId && c.Key == "month-6")).ToListAsync();
            Assert.Equal(8, month6.Count);
            Assert.All(month6, v =>
            {
                Assert.EndsWith("(AI demo)", v.Title);
                Assert.StartsWith(DemoSeeder.AiLabel, v.Description);
            });
        }

        var client = factory.CreateApiClient();
        (await client.LoginAsync(DemoAdmin, DemoSeeder.Password, cookies: true)).EnsureSuccessStatusCode();
        var titles = new List<string>();
        string? cursor = null;
        do
        {
            var page = await (await client.GetAsync("/api/v1/feed/videos" + (cursor is null ? "" : $"?cursor={Uri.EscapeDataString(cursor)}"))).JsonAsync();
            titles.AddRange(page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()!));
            cursor = page.GetProperty("nextCursor").ValueKind == JsonValueKind.Null ? null : page.GetProperty("nextCursor").GetString();
        } while (cursor is not null);

        Assert.Equal(8, titles.Count(t => t.EndsWith("(AI demo)")));
        Assert.Contains("A calm bedtime in 10 minutes", titles);
    }
}
