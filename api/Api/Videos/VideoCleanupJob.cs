using Api.Cohorts;
using Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Videos;

public interface IVideoCleanupJob
{
    Task<VideoCleanupResult> RunAsync(CancellationToken ct = default);
}

// The daily video cleanup (VideoService.CleanupAsync): stuck uploads become Failed and their uploaders
// are told; provider copies that should be gone are removed. One run at a time across copies of the API;
// logs counts only.
public class VideoCleanupJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<VideoCleanupJob> log) : IVideoCleanupJob
{
    public const string JobName = "video-cleanup";

    public async Task<VideoCleanupResult> RunAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var connection = await LockAsync(db, ct);
        if (connection is null)
        {
            log.LogInformation("Video cleanup skipped: another run is in progress");
            return new VideoCleanupResult(0, 0, 0, false);
        }

        var result = await scope.ServiceProvider.GetRequiredService<VideoService>().CleanupAsync(ct);
        var now = time.GetUtcNow();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO scheduled_job_runs (job_name, last_completed_at) VALUES ({JobName}, {now})
            ON CONFLICT (job_name) DO UPDATE SET last_completed_at = excluded.last_completed_at
            """, ct);
        log.LogInformation("Video cleanup finished: {Finished} finished late, {Failed} stuck marked failed, {Removed} provider copies removed, provider unavailable: {Unavailable}",
            result.Finished, result.Failed, result.ProviderCopiesRemoved, result.ProviderUnavailable);
        return result;
    }

    // A session-level advisory lock held for the run (the run makes its own transactions). Returns null
    // if another copy holds it.
    private static async Task<IAsyncDisposable?> LockAsync(AppDbContext db, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var got = await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock(hashtextextended({JobName}, 0)) AS \"Value\"").SingleAsync(ct);
        if (!got)
        {
            await db.Database.CloseConnectionAsync();
            return null;
        }
        return new Unlock(db);
    }

    private sealed class Unlock(AppDbContext db) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try { await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock(hashtextextended({JobName}, 0))"); }
            finally { await db.Database.CloseConnectionAsync(); }
        }
    }
}

// Runs the cleanup daily at Video:CleanupRunAtUtc (03:00), and at startup if the last run is over a day
// old. Off with Video:CleanupScheduleEnabled=false (tests run the job themselves).
public class VideoCleanupScheduler(
    IVideoCleanupJob job, IServiceScopeFactory scopes, IOptions<VideoSettings> settings, TimeProvider time, ILogger<VideoCleanupScheduler> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!settings.Value.CleanupScheduleEnabled) return;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var last = await db.ScheduledJobRuns.Where(r => r.JobName == VideoCleanupJob.JobName)
                .Select(r => (DateTimeOffset?)r.LastCompletedAt).SingleOrDefaultAsync(ct);
            if (last is null || time.GetUtcNow() - last > TimeSpan.FromDays(1)) await RunAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Video cleanup catch-up run failed");
        }

        while (!ct.IsCancellationRequested)
        {
            var delay = CohortScheduler.NextRun(time.GetUtcNow(), settings.Value.CleanupRunAtUtc) - time.GetUtcNow();
            try { await Task.Delay(delay, time, ct); }
            catch (OperationCanceledException) { return; }
            await RunAsync(ct);
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try { await job.RunAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Video cleanup run failed"); }
    }
}
