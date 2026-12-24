using Api.Cohorts;
using Api.Data;
using Api.Data.Entities;
using Api.Images;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Posting;

// Bound from "Posting".
public class PostingSettings
{
    // Deleted posts and comments are hidden at once and removed for good after this many days.
    public int RetentionDays { get; set; } = 30;
    // Runs the purge inside the API every day at PurgeRunAtUtc. Off in tests, or when another host runs it.
    public bool PurgeScheduleEnabled { get; set; } = true;
    public TimeOnly PurgeRunAtUtc { get; set; } = new(3, 0);
    // On: every new or edited post waits for a Moderator before anyone else sees it. Off (the default since
    // December 2026): posts publish at once, and only ones screening flags wait. Comments never do.
    public bool ReviewAllPosts { get; set; } = false;
}

public record PurgeResult(int Posts, int Comments, int Images = 0);

public interface IContentPurgeJob
{
    Task<PurgeResult> RunAsync(CancellationToken ct = default);
}

// Permanently removes posts and comments deleted more than RetentionDays ago, unless something has an
// open report: a reported comment keeps itself and its post; a reported post keeps itself and its
// comments. Removing a post removes its likes and remaining comments with it (cascade). Their pictures'
// stored copies are removed first; a row whose pictures couldn't be removed waits for the next run.
// Pictures uploaded but never attached to anything are removed after a day.
public class ContentPurgeJob(
    IServiceScopeFactory scopes, IOptions<PostingSettings> settings, TimeProvider time, ILogger<ContentPurgeJob> log)
    : IContentPurgeJob
{
    public const string JobName = "content-purge";

    public async Task<PurgeResult> RunAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = time.GetUtcNow();
        var cutoff = now.AddDays(-Math.Max(settings.Value.RetentionDays, 0));
        var open = db.ContentReports.Where(r => r.Status == ReportStatus.Open);
        var pictures = scope.ServiceProvider.GetRequiredService<ContentImageService>();

        var dueComments = db.PostComments
            .Where(c => c.DeletedAt != null && c.DeletedAt <= cutoff)
            .Where(c => !open.Any(r => r.TargetType == ReportTarget.Comment && r.TargetId == c.Id))
            .Where(c => !open.Any(r => r.TargetType == ReportTarget.Post && r.TargetId == c.PostId));
        var duePosts = db.Posts
            .Where(p => p.DeletedAt != null && p.DeletedAt <= cutoff)
            .Where(p => !open.Any(r => r.TargetType == ReportTarget.Post && r.TargetId == p.Id))
            .Where(p => !db.PostComments.Any(c => c.PostId == p.Id
                && open.Any(r => r.TargetType == ReportTarget.Comment && r.TargetId == c.Id)));

        var removedImages = await pictures.RemoveAsync(db.ContentImages.Where(i => i.RemovedAt == null
            && ((i.CommentId != null && (dueComments.Any(c => c.Id == i.CommentId) || duePosts.Any(p => db.PostComments.Any(c => c.Id == i.CommentId && c.PostId == p.Id))))
                || (i.PostId != null && duePosts.Any(p => p.Id == i.PostId)))), ct);
        removedImages += await pictures.RemoveAsync(pictures.Unattached(), ct);
        await db.ContentImages.Where(i => i.PostId == null && i.CommentId == null && i.RemovedAt != null).ExecuteDeleteAsync(ct);

        var kept = db.ContentImages.Where(i => i.RemovedAt == null);
        var comments = await dueComments.Where(c => !kept.Any(i => i.CommentId == c.Id)).ExecuteDeleteAsync(ct);
        var posts = await duePosts
            .Where(p => !kept.Any(i => i.PostId == p.Id))
            .Where(p => !kept.Any(i => db.PostComments.Any(c => c.Id == i.CommentId && c.PostId == p.Id)))
            .ExecuteDeleteAsync(ct);

        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO scheduled_job_runs (job_name, last_completed_at) VALUES ({JobName}, {now})
            ON CONFLICT (job_name) DO UPDATE SET last_completed_at = excluded.last_completed_at
            """, ct);
        log.LogInformation("Content purge finished: {Posts} posts, {Comments} comments, {Images} pictures removed", posts, comments, removedImages);
        return new PurgeResult(posts, comments, removedImages);
    }
}

// Daily at Posting:PurgeRunAtUtc (03:00 UTC, after the cohort job), with a catch-up run at startup if
// the last one was more than a day ago.
public class ContentPurgeScheduler(
    IContentPurgeJob job, IServiceScopeFactory scopes, IOptions<PostingSettings> settings, TimeProvider time,
    ILogger<ContentPurgeScheduler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!settings.Value.PurgeScheduleEnabled) return;

        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var last = await db.ScheduledJobRuns.Where(r => r.JobName == ContentPurgeJob.JobName)
                .Select(r => (DateTimeOffset?)r.LastCompletedAt).SingleOrDefaultAsync(ct);
            if (last is null || time.GetUtcNow() - last > TimeSpan.FromDays(1)) await RunAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Content purge catch-up run failed");
        }

        while (!ct.IsCancellationRequested)
        {
            var delay = CohortScheduler.NextRun(time.GetUtcNow(), settings.Value.PurgeRunAtUtc) - time.GetUtcNow();
            try { await Task.Delay(delay, time, ct); }
            catch (OperationCanceledException) { return; }
            await RunAsync(ct);
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try { await job.RunAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Content purge run failed");
        }
    }
}
