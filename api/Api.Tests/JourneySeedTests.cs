using Api.Data;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// Checks the migrations seeded the journey: one stage per SPEC.md age range, with real text and one milestone each.
[Collection("api")]
public class JourneySeedTests(ApiFactory factory)
{
    [Fact]
    public async Task Migration_SeedsSevenStagesWithOneWrittenMilestoneEach()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var stages = await db.JourneyStages.Include(s => s.Milestones).OrderBy(s => s.Id).ToListAsync();

        Assert.Equal(
            ["Expecting", "0–11 months", "12–35 months", "3–5 years", "6–8 years", "9–12 years", "13–17 years"],
            stages.Select(s => s.Name));
        Assert.Equal(
            [(null, null), (0, 11), (12, 35), (36, 71), (72, 107), (108, 155), (156, 215)],
            stages.Select(s => (s.MinAgeMonths, s.MaxAgeMonths)));
        Assert.All(stages, s =>
        {
            Assert.DoesNotContain(JourneySeed.Marker, s.Summary);
            var m = Assert.Single(s.Milestones);
            Assert.Equal(s.Id * 10 + 1, m.Id);
            Assert.DoesNotContain(JourneySeed.Marker, m.Title);
            Assert.DoesNotContain(JourneySeed.Marker, m.Description);
        });
    }
}
