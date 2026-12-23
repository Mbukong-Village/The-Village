using Api.Audit;
using Api.Data;
using Api.Data.Entities;
using Api.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Videos;

// Did the check alert, and how old the oldest waiting video was (null when the queue is empty).
public record QueueAlertResult(bool Alerted, TimeSpan? OldestWait, int AdminsNotified);

public interface IReviewQueueAlertJob
{
    Task<QueueAlertResult> RunAsync(CancellationToken ct = default);
}

// Tells every Admin when the oldest video waiting for review has waited more than 24 hours, at most once
// every 24 hours (VideoRules.ShouldAlertStale; the last alert is the newest ReviewQueueStale
// notification). Writes an audit entry with the wait in hours; logs only counts.
public class ReviewQueueAlertJob(IServiceScopeFactory scopes, TimeProvider time, ILogger<ReviewQueueAlertJob> log) : IReviewQueueAlertJob
{
    public async Task<QueueAlertResult> RunAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = time.GetUtcNow();

        // One run at a time across copies of the API.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('video-review-queue-alert', 0))", ct);
        var oldest = await db.Videos.Where(v => v.Status == VideoStatus.PendingReview && v.DeletedAt == null && v.SubmittedAt != null)
            .MinAsync(v => v.SubmittedAt, ct);
        var lastAlert = await db.Notifications.Where(n => n.Kind == NotificationKind.ReviewQueueStale).MaxAsync(n => (DateTimeOffset?)n.CreatedAt, ct);
        var wait = oldest is { } o ? now - o : (TimeSpan?)null;
        if (!VideoRules.ShouldAlertStale(oldest, lastAlert, now)) return new QueueAlertResult(false, wait, 0);

        var admins = await db.UserRoles.Join(db.Roles.Where(r => r.Name == Role.Admin), ur => ur.RoleId, r => r.Id, (ur, _) => ur.UserId)
            .Distinct().ToListAsync(ct);
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        foreach (var admin in admins) notifications.Add(admin, NotificationKind.ReviewQueueStale);
        scope.ServiceProvider.GetRequiredService<AuditLog>().Record(null, AuditActions.ReviewQueueStale, "videos", null,
            new { oldestWaitHours = (int)wait!.Value.TotalHours, adminsNotified = admins.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        log.LogWarning("The video review queue is stale: oldest waiting {Hours} hours; {Admins} admins notified", (int)wait.Value.TotalHours, admins.Count);
        return new QueueAlertResult(true, wait, admins.Count);
    }
}

// Checks the queue every hour (Video:QueueAlertEnabled, off in tests, which run the job themselves).
public class ReviewQueueAlertScheduler(IReviewQueueAlertJob job, IOptions<VideoSettings> settings, TimeProvider time, ILogger<ReviewQueueAlertScheduler> log)
    : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!settings.Value.QueueAlertEnabled) return;
        while (!ct.IsCancellationRequested)
        {
            try { await job.RunAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The video review queue check failed"); }
            try { await Task.Delay(Every, time, ct); }
            catch (OperationCanceledException) { return; }
        }
    }
}
