using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Tests;

// The creator_profiles and pending_provider_deletions tables (migration CreatorProfiles).
[Collection("api")]
public class CreatorProfileTableTests(ApiFactory factory)
{
    private readonly TestPosting t = new(factory);
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private Task SaveAsync(object row) => t.Db(async db => { db.Add(row); await db.SaveChangesAsync(); });

    // The database refuses the row, by the constraint named.
    private async Task RefusedByAsync(string constraint, object row)
    {
        var e = await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(row));
        Assert.Equal(constraint, Assert.IsType<PostgresException>(e.InnerException).ConstraintName);
    }

    private static CreatorProfile Profile(Guid user, string? bio = "I share what worked for our twins.", bool pending = false) =>
        new() { UserId = user, Bio = bio, BioPendingReview = pending, CreatedAt = Now, UpdatedAt = Now };

    [Fact]
    public async Task AProfile_IsOnePerPerson_AndGoesWithTheirAccount()
    {
        var user = await t.WriterAsync(Role.Mentor);
        await SaveAsync(Profile(user));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Profile(user)));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Profile(Guid.NewGuid())));   // no such user

        await t.Db(db => db.Users.Where(u => u.Id == user).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.CreatorProfiles.AnyAsync(p => p.UserId == user)));
    }

    [Fact]
    public async Task TheBio_Is1To200Characters_OrNone()
    {
        await SaveAsync(Profile(await t.WriterAsync(Role.Mentor), bio: null));
        await SaveAsync(Profile(await t.WriterAsync(Role.Mentor), bio: new string('a', 200)));
        await RefusedByAsync("ck_creator_profiles_bio", Profile(await t.WriterAsync(Role.Mentor), bio: "   "));
        // Over 200 is refused by the column's length before the check.
        var tooLong = Profile(await t.WriterAsync(Role.Mentor), bio: new string('a', 201));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(tooLong));
    }

    [Fact]
    public async Task OnlyABio_CanWaitForReview()
    {
        await SaveAsync(Profile(await t.WriterAsync(Role.Mentor), pending: true));
        await RefusedByAsync("ck_creator_profiles_pending", Profile(await t.WriterAsync(Role.Mentor), bio: null, pending: true));
    }

    [Fact]
    public async Task APendingDeletion_IsKeptOncePerCopy()
    {
        var id = Guid.NewGuid().ToString();
        await SaveAsync(new PendingProviderDeletion { Id = Guid.NewGuid(), ProviderVideoId = id, RequestedAt = Now });
        await RefusedByAsync("ix_pending_provider_deletions_provider_video_id",
            new PendingProviderDeletion { Id = Guid.NewGuid(), ProviderVideoId = id, RequestedAt = Now });
        await RefusedByAsync("ck_pending_provider_deletions_attempts",
            new PendingProviderDeletion { Id = Guid.NewGuid(), ProviderVideoId = Guid.NewGuid().ToString(), RequestedAt = Now, Attempts = -1 });
    }
}
