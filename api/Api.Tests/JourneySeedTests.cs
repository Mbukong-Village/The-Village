using Api.Data;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

// Checks the migration seeded the journey: one stage per SPEC.md age range, three placeholder milestones each.
[Collection("api")]
public class JourneySeedTests(ApiFactory factory)
{
    [Fact]
    public async Task Migration_SeedsSevenStagesWithThreePlaceholderMilestonesEach()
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
            Assert.StartsWith(JourneySeed.Marker, s.Summary);
            Assert.Equal(3, s.Milestones.Count);
            Assert.All(s.Milestones, m =>
            {
                Assert.StartsWith(JourneySeed.Marker, m.Title);
                Assert.StartsWith(JourneySeed.Marker, m.Description);
            });
        });
    }
}
