using Api.Data.Entities;
using Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Tests;

// The Kids Zone tables (migration KidsZone): kids_zone_pins, kids_watch_history, kids_child_settings.
[Collection("api")]
public class KidsZoneTableTests(ApiFactory factory)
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

    private async Task<(Guid Parent, Guid Child)> ChildAsync()
    {
        var parent = await t.WriterAsync(Role.Parent);
        var family = new Family { Id = Guid.NewGuid(), OwnerUserId = parent, CreatedAt = Now };
        var child = new Child { Id = Guid.NewGuid(), FamilyId = family.Id, Nickname = "Kid", BirthYear = 2024, BirthMonth = 3, CreatedAt = Now };
        await t.Db(async db => { db.Add(family); db.Add(child); await db.SaveChangesAsync(); });
        return (parent, child.Id);
    }

    private async Task<Guid> VideoAsync()
    {
        var community = await t.TopicAsync();
        var video = new Video
        {
            Id = Guid.NewGuid(), UploaderId = await t.WriterAsync(Role.Mentor), CommunityId = community,
            ProviderVideoId = Guid.NewGuid().ToString(), Title = "A video", Status = VideoStatus.Draft, ContentType = "video/mp4",
            DeclaredSizeBytes = 1000, UploadExpiresAt = Now.AddHours(1), CreatedAt = Now,
        };
        await SaveAsync(video);
        return video.Id;
    }

    private static KidsZonePin Pin(Guid user, string hash = "AQAAAAI...", int failed = 0) =>
        new() { UserId = user, PinHash = hash, FailedAttempts = failed, UpdatedAt = Now };

    private static KidsWatchEntry Watch(Guid child, Guid? video, int seconds = 30, DateTimeOffset? started = null) =>
        new() { Id = Guid.NewGuid(), ChildId = child, VideoId = video, StartedAt = started ?? Now, Seconds = seconds };

    private static KidsChildSettings Settings(Guid child, int? daily = null, int extra = 0, DateOnly? extraDate = null, string zone = "Europe/London") =>
        new() { ChildId = child, DailyMinutes = daily, TimeZone = zone, ExtraMinutesToday = extra, ExtraMinutesDate = extraDate, UpdatedAt = Now };

    [Fact]
    public async Task APin_IsOnePerAccount_AndGoesWithIt()
    {
        var parent = await t.WriterAsync(Role.Parent);
        await SaveAsync(Pin(parent));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Pin(parent)));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Pin(Guid.NewGuid())));   // no such user

        await t.Db(db => db.Users.Where(u => u.Id == parent).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.KidsZonePins.AnyAsync(p => p.UserId == parent)));
    }

    [Fact]
    public async Task APin_NeedsAHash_AndNoNegativeAttempts()
    {
        await RefusedByAsync("ck_kids_zone_pins_hash", Pin(await t.WriterAsync(Role.Parent), hash: ""));
        await RefusedByAsync("ck_kids_zone_pins_failed_attempts", Pin(await t.WriterAsync(Role.Parent), failed: -1));
    }

    [Fact]
    public async Task History_GoesWithTheChild_AndOutlivesTheVideoRow()
    {
        var (_, child) = await ChildAsync();
        var video = await VideoAsync();
        var entry = Watch(child, video);
        await SaveAsync(entry);
        await RefusedByAsync("ck_kids_watch_history_seconds", Watch(child, video, seconds: -1));

        // The video row goes: the entry stays, without a video ("No longer available").
        await t.Db(db => db.Videos.Where(v => v.Id == video).ExecuteDeleteAsync());
        Assert.Null(await t.Db(db => db.KidsWatchHistory.Where(w => w.Id == entry.Id).Select(w => w.VideoId).SingleAsync()));

        await t.Db(db => db.Children.Where(c => c.Id == child).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.KidsWatchHistory.AnyAsync(w => w.ChildId == child)));
    }

    [Fact]
    public async Task History_HasItsNewestFirstIndex()
    {
        var definition = await t.Db(db => db.Database.SqlQuery<string>(
            $"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE tablename = 'kids_watch_history' AND indexdef LIKE '%started_at DESC%'").SingleAsync());
        Assert.Contains("(child_id, started_at DESC)", definition);
    }

    [Fact]
    public async Task Settings_AreOnePerChild_PlayNextOffByDefault_AndGoWithTheChild()
    {
        var (_, child) = await ChildAsync();
        await t.Db(db => db.Database.ExecuteSqlAsync(
            $"INSERT INTO kids_child_settings (child_id, time_zone, extra_minutes_today, updated_at) VALUES ({child}, 'UTC', 0, now())"));
        Assert.False(await t.Db(db => db.KidsSettings.Where(s => s.ChildId == child).Select(s => s.PlayNext).SingleAsync()));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Settings(child)));
        await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(Settings(Guid.NewGuid())));   // no such child

        await t.Db(db => db.Children.Where(c => c.Id == child).ExecuteDeleteAsync());
        Assert.False(await t.Db(db => db.KidsSettings.AnyAsync(s => s.ChildId == child)));
    }

    [Fact]
    public async Task DailyMinutes_Are15To240_OrNone()
    {
        await SaveAsync(Settings((await ChildAsync()).Child, daily: null));
        await SaveAsync(Settings((await ChildAsync()).Child, daily: 15));
        await SaveAsync(Settings((await ChildAsync()).Child, daily: 240));
        await RefusedByAsync("ck_kids_child_settings_daily_minutes", Settings((await ChildAsync()).Child, daily: 14));
        await RefusedByAsync("ck_kids_child_settings_daily_minutes", Settings((await ChildAsync()).Child, daily: 241));
    }

    [Fact]
    public async Task ExtraMinutes_NeedTheirDate_AndATimeZoneIsRequired()
    {
        await SaveAsync(Settings((await ChildAsync()).Child, daily: 30, extra: 15, extraDate: new DateOnly(2026, 12, 23)));
        await RefusedByAsync("ck_kids_child_settings_extra_minutes", Settings((await ChildAsync()).Child, extra: 15));
        await RefusedByAsync("ck_kids_child_settings_extra_minutes", Settings((await ChildAsync()).Child, extra: -15, extraDate: new DateOnly(2026, 12, 23)));
        await RefusedByAsync("ck_kids_child_settings_time_zone", Settings((await ChildAsync()).Child, zone: ""));
    }
}
