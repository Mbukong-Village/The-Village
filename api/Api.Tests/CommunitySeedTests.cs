using Api.Cohorts;
using Api.Data;
using Api.Data.Entities;
using Api.Journey;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Api.Tests;

// Checks the migration seeded the eight placeholder Topic communities with valid age tags,
// and that the Monthly sync leaves them alone.
[Collection("api")]
public class CommunitySeedTests(ApiFactory factory)
{
    [Fact]
    public async Task Migration_SeedsEightPlaceholderTopics_TaggedWithAgeRanges()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var seeded = CommunitySeed.Communities.Select(c => c.Id).ToList();
        var topics = await db.Communities.Include(c => c.AgeRanges)
            .Where(c => seeded.Contains(c.Id)).OrderBy(c => c.SortOrder).ToListAsync();

        Assert.Equal(
            ["Sleep", "Feeding and Nutrition", "Potty Training", "Working Parents", "Starting School",
             "Screen Time", "Health and Wellbeing", "Parent Self-care"],
            topics.Select(c => c.Name));
        var codes = AgeCalculationEngine.AgeRanges.Select(r => r.Key).ToHashSet();
        Assert.All(topics, c =>
        {
            Assert.Equal(CommunityKind.Topic, c.Kind);
            Assert.Null(c.Key);
            Assert.Null(c.MonthNumber);
            Assert.True(c.IsActive);
            Assert.False(c.IsArchived);
            Assert.DoesNotContain(JourneySeed.Marker, c.Description);
            Assert.NotEmpty(c.AgeRanges);
            Assert.All(c.AgeRanges, r => Assert.Contains(r.AgeRangeCode, codes));
        });
        Assert.Equal(["12-35m", "3-5y"], topics.Single(c => c.Name == "Potty Training").AgeRanges.Select(r => r.AgeRangeCode).Order());
    }

    [Fact]
    public async Task MonthlySync_LeavesTopicCommunitiesAlone()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var before = await db.Communities.AsNoTracking().Where(c => c.Kind == CommunityKind.Topic)
            .Select(c => new { c.Id, c.Name, c.SortOrder, c.IsActive }).OrderBy(c => c.Id).ToListAsync();

        await scope.ServiceProvider.GetRequiredService<CommunitySync>().SyncAsync();

        var after = await db.Communities.AsNoTracking().Where(c => c.Kind == CommunityKind.Topic)
            .Select(c => new { c.Id, c.Name, c.SortOrder, c.IsActive }).OrderBy(c => c.Id).ToListAsync();
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task TopicNames_AreUniqueIgnoringCase()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Communities.Add(new Community
        {
            Id = Guid.NewGuid(), Name = "sLEEP", Kind = CommunityKind.Topic, CreatedAt = DateTimeOffset.UtcNow,
        });

        var e = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(e.InnerException).SqlState);
    }
}
