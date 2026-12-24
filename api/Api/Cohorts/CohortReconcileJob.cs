using Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Cohorts;

public record CohortJobResult(int Families, int Moves, int Failed);

// Reconciles every family's Monthly communities. Callable from the in-app scheduler, the Admin
// endpoint, or later an Azure Functions timer: anything that can resolve this interface.
public interface ICohortReconcileJob
{
    Task<CohortJobResult> RunAsync(CancellationToken ct = default);
}

// Goes through families in batches (by id), with a fresh DbContext per batch so memory stays flat.
// Because Reconcile works from the children's ages rather than from what changed, any run puts
// everyone right, however many days were missed. One family failing doesn't stop the rest.
public class CohortReconcileJob(
    IServiceScopeFactory scopes, IOptions<CohortSettings> settings, TimeProvider time, ILogger<CohortReconcileJob> log)
    : ICohortReconcileJob
{
    public const string JobName = "cohort-reconcile";

    public async Task<CohortJobResult> RunAsync(CancellationToken ct = default)
    {
        var batchSize = Math.Max(settings.Value.BatchSize, 1);
        int families = 0, moves = 0, failed = 0;
        Guid? after = null;

        while (true)
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cohorts = scope.ServiceProvider.GetRequiredService<CohortService>();

            var ids = await db.Families.AsNoTracking()
                .Where(f => after == null || f.Id > after)
                .OrderBy(f => f.Id).Select(f => f.Id).Take(batchSize)
                .ToListAsync(ct);
            if (ids.Count == 0) break;

            foreach (var id in ids)
            {
                try { moves += (await cohorts.ReconcileAsync(id, ct)).Events; }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    failed++;
                    db.ChangeTracker.Clear();
                    log.LogError(e, "Cohort reconcile failed for family {FamilyId}", id);
                }
            }
            families += ids.Count;
            after = ids[^1];
        }

        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = time.GetUtcNow();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO scheduled_job_runs (job_name, last_completed_at) VALUES ({JobName}, {now})
                ON CONFLICT (job_name) DO UPDATE SET last_completed_at = excluded.last_completed_at
                """, ct);
        }

        log.LogInformation("Cohort reconcile finished: {Families} families, {Moves} moves, {Failed} failed",
            families, moves, failed);
        return new CohortJobResult(families, moves, failed);
    }
}

// Runs the job every day at Cohorts:RunAtUtc (02:00 UTC). On startup it catches up if the last
// completed run was more than a day ago (a missed day or a restart). Off when Cohorts:ScheduleEnabled
// is false, e.g. when an Azure Functions timer calls ICohortReconcileJob instead.
public class CohortScheduler(
    ICohortReconcileJob job, IServiceScopeFactory scopes, IOptions<CohortSettings> settings, TimeProvider time,
    ILogger<CohortScheduler> log) : BackgroundService
{
    public static DateTimeOffset NextRun(DateTimeOffset now, TimeOnly runAtUtc)
    {
        var utc = now.ToUniversalTime();
        var today = new DateTimeOffset(utc.Date.Add(runAtUtc.ToTimeSpan()), TimeSpan.Zero);
        return today > utc ? today : today.AddDays(1);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!settings.Value.ScheduleEnabled) return;

        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var last = await db.ScheduledJobRuns.Where(r => r.JobName == CohortReconcileJob.JobName)
                .Select(r => (DateTimeOffset?)r.LastCompletedAt).SingleOrDefaultAsync(ct);
            if (last is null || time.GetUtcNow() - last > TimeSpan.FromDays(1)) await RunAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Cohort catch-up run failed");
        }

        while (!ct.IsCancellationRequested)
        {
            var delay = NextRun(time.GetUtcNow(), settings.Value.RunAtUtc) - time.GetUtcNow();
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
            log.LogError(e, "Cohort reconcile run failed");
        }
    }
}
