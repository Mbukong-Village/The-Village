using Api.Data;
using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;
using static Api.Tests.Infrastructure.TestFamily;

namespace Api.Tests;

[Collection("api")]
public class FamilyDashboardTests(ApiFactory factory)
{
    private async Task<(HttpClient Client, Guid UserId)> ParentAsync(string? displayName = null)
    {
        var client = await factory.CookieClientAsync(await factory.CreateUserAsync("Parent"));
        if (displayName is not null)
            (await client.PutAsJsonAsync("/api/v1/users/me",
                new { firstName = "Pat", lastName = "Lee", displayName })).EnsureSuccessStatusCode();
        var me = await (await client.GetAsync("/api/v1/users/me")).JsonAsync();
        return (client, me.GetProperty("id").GetGuid());
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    [Fact]
    public async Task ParentWithNoChildren_GetsEmptyDashboard_AndOneFamilyIsCreated()
    {
        var (parent, userId) = await ParentAsync(displayName: "Pat L");
        Assert.Equal(0, await WithDbAsync(db => db.Families.CountAsync(f => f.OwnerUserId == userId)));

        var res = await parent.GetAsync(Dashboard);
        await parent.GetAsync(Dashboard);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.JsonAsync();
        Assert.Equal("Pat L", body.GetProperty("displayName").GetString());
        Assert.Equal(0, body.GetProperty("children").GetArrayLength());
        Assert.Equal(1, await WithDbAsync(db => db.Families.CountAsync(f => f.OwnerUserId == userId)));
    }

    [Fact]
    public async Task EachChild_GetsAgeRangeStageSummaryAndOneMilestone()
    {
        var (parent, _) = await ParentAsync();
        await parent.AddChildIdAsync("Baby", monthsOld: -2);
        await parent.AddChildIdAsync("Toddler", monthsOld: 20);

        var children = (await (await parent.GetAsync(Dashboard)).JsonAsync()).GetProperty("children");

        // Oldest first, expected babies last.
        var toddler = children[0];
        Assert.Equal("Toddler", toddler.GetProperty("nickname").GetString());
        Assert.Equal("1 year 8 months", toddler.GetProperty("ageLabel").GetString());
        Assert.Equal("12-35m", toddler.GetProperty("ageRange").GetProperty("key").GetString());
        AssertStage(toddler, "12–35 months", "Walking and first words");

        var baby = children[1];
        Assert.Equal("Expecting", baby.GetProperty("ageLabel").GetString());
        AssertStage(baby, "Expecting", "Getting ready for birth");

        static void AssertStage(JsonElement child, string name, string milestone)
        {
            var stage = child.GetProperty("stage");
            Assert.Equal(name, stage.GetProperty("name").GetString());
            Assert.False(string.IsNullOrWhiteSpace(stage.GetProperty("summary").GetString()));
            var milestones = stage.GetProperty("milestones");
            Assert.Equal(1, milestones.GetArrayLength());
            Assert.Equal(milestone, milestones[0].GetProperty("title").GetString());
        }
    }

    [Fact]
    public async Task StageText_ComesFromTheDatabase()
    {
        // The 6–8 years stage is used only by this test, so editing it can't affect the others.
        var (parent, _) = await ParentAsync();
        await parent.AddChildIdAsync("Schoolkid", monthsOld: 80);
        var original = await WithDbAsync(db => db.JourneyStages.Where(s => s.Id == 5).Select(s => s.Summary).SingleAsync());

        try
        {
            await WithDbAsync(db => db.JourneyStages.Where(s => s.Id == 5)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Summary, "Edited by the content team")));

            var child = (await (await parent.GetAsync(Dashboard)).JsonAsync()).GetProperty("children")[0];

            Assert.Equal("Edited by the content team", child.GetProperty("stage").GetProperty("summary").GetString());
        }
        finally
        {
            await WithDbAsync(db => db.JourneyStages.Where(s => s.Id == 5)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Summary, original)));
        }
    }

    [Fact]
    public async Task ChildWhoHasTurned18_IsShownWithoutRangeOrStage()
    {
        var (parent, userId) = await ParentAsync();
        await parent.GetAsync(Dashboard); // creates the family
        var (y, m) = MonthsAgo(216);
        await WithDbAsync(async db =>
        {
            var family = await db.Families.SingleAsync(f => f.OwnerUserId == userId);
            db.Children.Add(new Child
            {
                Id = Guid.NewGuid(), FamilyId = family.Id, Nickname = "Grown",
                BirthYear = y, BirthMonth = m, CreatedAt = DateTimeOffset.UtcNow,
            });
            return await db.SaveChangesAsync();
        });

        var res = await parent.GetAsync(Dashboard);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var child = (await res.JsonAsync()).GetProperty("children")[0];
        Assert.Equal("18+", child.GetProperty("ageLabel").GetString());
        Assert.Equal(JsonValueKind.Null, child.GetProperty("ageRange").ValueKind);
        Assert.Equal(JsonValueKind.Null, child.GetProperty("stage").ValueKind);
    }

    [Fact]
    public async Task Dashboard_ShowsOnlyTheParentsOwnChildren()
    {
        var (parentA, _) = await ParentAsync();
        var (parentB, _) = await ParentAsync();
        await parentA.AddChildIdAsync("Mine", monthsOld: 5);
        await parentB.AddChildIdAsync("Not mine", monthsOld: 5);

        var children = (await (await parentA.GetAsync(Dashboard)).JsonAsync()).GetProperty("children");

        Assert.Equal(["Mine"], children.EnumerateArray().Select(c => c.GetProperty("nickname").GetString()));
    }

    [Fact]
    public async Task SignedOut_Is401_AndNonParent_Is403()
    {
        var mentor = await factory.CookieClientAsync(await factory.CreateUserAsync("Mentor"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateApiClient().GetAsync(Dashboard)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mentor.GetAsync(Dashboard)).StatusCode);
    }
}
