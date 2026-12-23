using Api.Audit;
using Api.Data;
using Api.Data.Entities;
using Api.Notifications;
using Api.Posting;
using Api.Profiles;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Videos;

// A video waiting for review, as a reviewer sees it.
public record VideoReviewItem(
    Guid Id, string Title, string? Description, PublicProfile Author, IReadOnlyList<string> UploaderRoles, bool IsFirstVideo,
    Guid CommunityId, string CommunityName, double? DurationSeconds, string? ThumbnailUrl, DateTimeOffset CreatedAt,
    DateTimeOffset SubmittedAt, bool FlaggedByScreening, DateTimeOffset? DeclaredAt);

public record VideoDecision(Guid VideoId, string Status);

// An open report on a video, for Moderators. The note is the reporter's own words: shown here, never logged.
public record VideoReportItem(Guid Id, Guid VideoId, string VideoTitle, string VideoStatus, string Reason, string? Note, DateTimeOffset CreatedAt);

/*
 * Video moderation (SPEC.md Sprint 5): the review queue, decisions, removing and restoring, and reports.
 * Reviewers are Moderators and Admins; only Admins set kid-safe and restore. Every decision, removal and
 * restore writes, in one transaction with the status move: a VideoReview row or VideoRemoval evidence,
 * an audit entry, and a notification to the uploader. Moves are guarded (PublishingService), so a second
 * reviewer acting at the same moment gets a conflict, not a second decision. Notes and report text are
 * never logged.
 */
public class VideoModerationService(
    AppDbContext db, PublishingService publishing, NotificationService notifications, AuditLog audit, TimeProvider time)
{
    public const int PageSize = 20;

    // ---- The queue ----

    public async Task<VideoResult<ItemsPage<VideoReviewItem>>> QueueAsync(Guid userId, string? cursor = null, CancellationToken ct = default)
    {
        if (!(await publishing.ViewerAsync(userId, ct)).IsReviewer) return VideoError.NotModerator;
        var query = db.Videos.AsNoTracking().Where(v => v.Status == VideoStatus.PendingReview && v.DeletedAt == null && v.SubmittedAt != null);
        if (PostService.Cursor.Decode(cursor) is { } c)
            query = query.Where(v => EF.Functions.GreaterThan(ValueTuple.Create(v.SubmittedAt!.Value, v.Id), ValueTuple.Create(c.At, c.Id)));
        var rows = await query.OrderBy(v => v.SubmittedAt).ThenBy(v => v.Id).Take(PageSize + 1).ToListAsync(ct);
        var page = rows.Take(PageSize).ToList();

        var uploaders = page.Select(v => v.UploaderId).Distinct().ToList();
        var authors = await PublicProfile.ForUsersAsync(db, uploaders, ct);
        var roles = (await db.UserRoles.Where(ur => uploaders.Contains(ur.UserId))
                .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name }).ToListAsync(ct))
            .GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.Name!).Order().ToList());
        var published = (await db.Videos.Where(v => uploaders.Contains(v.UploaderId) && v.PublishedAt != null)
            .Select(v => v.UploaderId).Distinct().ToListAsync(ct)).ToHashSet();
        var communityIds = page.Select(v => v.CommunityId).Distinct().ToList();
        var communities = await db.Communities.Where(x => communityIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var ids = page.Select(v => v.Id).ToList();
        var declared = await db.RightsDeclarations.Where(d => ids.Contains(d.VideoId)).ToDictionaryAsync(d => d.VideoId, d => d.AcceptedAt, ct);

        var items = page.Select(v => new VideoReviewItem(
            v.Id, v.Title, v.Description, authors[v.UploaderId], roles.GetValueOrDefault(v.UploaderId, []), !published.Contains(v.UploaderId),
            v.CommunityId, communities.GetValueOrDefault(v.CommunityId, ""), v.DurationSeconds, publishing.Thumbnail(v), v.CreatedAt,
            v.SubmittedAt!.Value, v.FlaggedByScreening, declared.TryGetValue(v.Id, out var at) ? at : null)).ToList();
        var next = rows.Count > PageSize ? PostService.Cursor.Encode(page[^1].SubmittedAt!.Value, page[^1].Id) : null;
        return new VideoResult<ItemsPage<VideoReviewItem>>(new ItemsPage<VideoReviewItem>(items, next));
    }

    // A short-lived link for a reviewer to watch a video before deciding.
    public Task<VideoResult<PlaybackView>> PlaybackAsync(Guid userId, Guid videoId, CancellationToken ct = default) =>
        publishing.PlaybackAsync(userId, videoId, reviewing: true, ct);

    // ---- Decisions ----

    public async Task<VideoResult<VideoDecision>> ApproveAsync(Guid userId, Guid videoId, DateTimeOffset seen, bool kidSafe = false, CancellationToken ct = default)
    {
        var viewer = await publishing.ViewerAsync(userId, ct);
        if (!viewer.IsReviewer) return VideoError.NotModerator;
        if (kidSafe && !viewer.IsAdmin) return VideoError.KidSafeAdminOnly;
        var check = await CheckDecisionAsync(userId, videoId, seen, ct);
        if (check.Error is { } error) return error;

        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await publishing.PublishAsync(videoId, seen, userId, kidSafe, now, ct) == 0) return VideoError.NotAwaitingReview;
        db.VideoReviews.Add(new VideoReview { Id = Guid.NewGuid(), VideoId = videoId, ReviewerId = userId, Decision = VideoReviewDecision.Approved, KidSafe = kidSafe, CreatedAt = now });
        audit.Record(userId, AuditActions.VideoApproved, "video", videoId, new { kidSafe });
        notifications.Add(check.UploaderId, NotificationKind.VideoApproved, videoId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new VideoResult<VideoDecision>(new VideoDecision(videoId, VideoService.StatusName(VideoStatus.Published)));
    }

    public async Task<VideoResult<VideoDecision>> RejectAsync(Guid userId, Guid videoId, DateTimeOffset seen, string? reason, string? note, CancellationToken ct = default)
    {
        if (!(await publishing.ViewerAsync(userId, ct)).IsReviewer) return VideoError.NotModerator;
        var checkedReason = VideoRules.CheckReason(reason, note);
        if (checkedReason.Error is { } reasonError) return reasonError;
        var check = await CheckDecisionAsync(userId, videoId, seen, ct);
        if (check.Error is { } error) return error;

        var now = time.GetUtcNow();
        var code = checkedReason.Reason!.Value;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await publishing.RejectAsync(videoId, seen, userId, code, checkedReason.Note, now, ct) == 0) return VideoError.NotAwaitingReview;
        db.VideoReviews.Add(new VideoReview
        {
            Id = Guid.NewGuid(), VideoId = videoId, ReviewerId = userId, Decision = VideoReviewDecision.Rejected, Reason = code, Note = checkedReason.Note, CreatedAt = now,
        });
        audit.Record(userId, AuditActions.VideoRejected, "video", videoId, new { reason = code.ToString(), withNote = checkedReason.Note is not null });
        notifications.Add(check.UploaderId, NotificationKind.VideoRejected, videoId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new VideoResult<VideoDecision>(new VideoDecision(videoId, VideoService.StatusName(VideoStatus.Rejected)));
    }

    // The video must be waiting, not the reviewer's own, and still the version they saw.
    private async Task<(Guid UploaderId, VideoError? Error)> CheckDecisionAsync(Guid userId, Guid videoId, DateTimeOffset seen, CancellationToken ct)
    {
        var video = await db.Videos.AsNoTracking().Where(v => v.Id == videoId && v.DeletedAt == null)
            .Select(v => new { v.UploaderId, v.Status, v.SubmittedAt }).SingleOrDefaultAsync(ct);
        if (video is null) return (default, VideoError.VideoNotFound);
        if (video.UploaderId == userId) return (default, VideoError.CannotReviewOwn);
        if (video.Status != VideoStatus.PendingReview) return (default, VideoError.NotAwaitingReview);
        if (video.SubmittedAt != seen) return (default, VideoError.ChangedDuringReview);
        return (video.UploaderId, null);
    }

    // ---- Removing and restoring ----

    // A reviewer takes down a published video: hidden at once, with evidence kept. Its open reports are
    // marked acted on. The provider's copy stays, so an Admin can restore it.
    public async Task<VideoResult<VideoDecision>> RemoveAsync(Guid userId, Guid videoId, string? reason, string? note, CancellationToken ct = default)
    {
        if (!(await publishing.ViewerAsync(userId, ct)).IsReviewer) return VideoError.NotModerator;
        var checkedReason = VideoRules.CheckReason(reason, note);
        if (checkedReason.Error is { } reasonError) return reasonError;
        var video = await db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == videoId && v.DeletedAt == null, ct);
        if (video is null) return VideoError.VideoNotFound;
        if (video.Status != VideoStatus.Published) return VideoError.NotPublished;

        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await publishing.UnpublishAsync(videoId, ct) == 0) return VideoError.NotPublished;
        db.VideoRemovals.Add(new VideoRemoval
        {
            Id = Guid.NewGuid(), VideoId = videoId, RemovedById = userId, Reason = checkedReason.Reason!.Value, Note = checkedReason.Note, RemovedAt = now,
            UploaderId = video.UploaderId, CommunityId = video.CommunityId, Title = video.Title, Description = video.Description,
        });
        var reports = await db.ContentReports.Where(r => r.TargetType == ReportTarget.Video && r.TargetId == videoId && r.Status == ReportStatus.Open)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, ReportStatus.Actioned).SetProperty(r => r.ResolvedAt, now).SetProperty(r => r.ResolvedById, userId), ct);
        audit.Record(userId, AuditActions.VideoRemoved, "video", videoId, new { reason = checkedReason.Reason.ToString(), withNote = checkedReason.Note is not null, reportsActioned = reports });
        notifications.Add(video.UploaderId, NotificationKind.VideoRemoved, videoId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new VideoResult<VideoDecision>(new VideoDecision(videoId, VideoService.StatusName(VideoStatus.Removed)));
    }

    // Admins only: the video is published again; the evidence row stays, marked restored.
    public async Task<VideoResult<VideoDecision>> RestoreAsync(Guid userId, Guid videoId, CancellationToken ct = default)
    {
        if (!(await publishing.ViewerAsync(userId, ct)).IsAdmin) return VideoError.NotAdmin;
        var video = await db.Videos.AsNoTracking().Where(v => v.Id == videoId && v.DeletedAt == null)
            .Select(v => new { v.UploaderId, v.Status }).SingleOrDefaultAsync(ct);
        if (video is null) return VideoError.VideoNotFound;
        if (video.Status != VideoStatus.Removed) return VideoError.NotRemoved;

        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await publishing.RepublishAsync(videoId, ct) == 0) return VideoError.NotRemoved;
        await db.VideoRemovals.Where(r => r.VideoId == videoId && r.RestoredAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.RestoredAt, now).SetProperty(r => r.RestoredById, userId), ct);
        audit.Record(userId, AuditActions.VideoRestored, "video", videoId);
        notifications.Add(video.UploaderId, NotificationKind.VideoRestored, videoId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new VideoResult<VideoDecision>(new VideoDecision(videoId, VideoService.StatusName(VideoStatus.Published)));
    }

    // ---- Reports ----

    // Any member who can see a published video (not their own) can report it, once.
    public async Task<VideoResult<bool>> ReportAsync(Guid userId, Guid videoId, string? reason, string? note, CancellationToken ct = default)
    {
        var viewer = await publishing.ViewerAsync(userId, ct);
        var video = await db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == videoId, ct);
        if (video is null) return VideoError.VideoNotFound;
        if (await publishing.AccessAsync(viewer, video, watch: false, ct) is ({ } error, var join))
            return new VideoResult<bool>(false, error == VideoError.NotAMember ? error : VideoError.VideoNotFound, Join: join);
        if (video.UploaderId == userId) return VideoError.CannotReportOwn;
        var code = reason?.Trim().ToLowerInvariant();
        if (code is null || !VideoRules.ReportReasons.Contains(code)) return VideoError.ReasonInvalid;
        var cleaned = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (cleaned is { Length: > ContentReport.MaxNoteLength }) return VideoError.NoteTooLong;

        if (await db.ContentReports.AnyAsync(r => r.TargetType == ReportTarget.Video && r.TargetId == videoId && r.ReporterId == userId, ct))
            return new VideoResult<bool>(true);
        db.ContentReports.Add(new ContentReport
        {
            Id = Guid.NewGuid(), TargetType = ReportTarget.Video, TargetId = videoId, ReporterId = userId, Reason = code, Note = cleaned,
            Status = ReportStatus.Open, CreatedAt = time.GetUtcNow(),
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // The same person reporting twice at once: the first one counts.
        }
        return new VideoResult<bool>(true);
    }

    public async Task<VideoResult<ItemsPage<VideoReportItem>>> OpenReportsAsync(Guid userId, string? cursor = null, CancellationToken ct = default)
    {
        if (!(await publishing.ViewerAsync(userId, ct)).IsReviewer) return VideoError.NotModerator;
        var query = db.ContentReports.AsNoTracking().Where(r => r.TargetType == ReportTarget.Video && r.Status == ReportStatus.Open);
        if (PostService.Cursor.Decode(cursor) is { } c)
            query = query.Where(r => EF.Functions.GreaterThan(ValueTuple.Create(r.CreatedAt, r.Id), ValueTuple.Create(c.At, c.Id)));
        var rows = await query.Join(db.Videos, r => r.TargetId, v => v.Id, (r, v) => new { r, v.Title, v.Status })
            .OrderBy(x => x.r.CreatedAt).ThenBy(x => x.r.Id).Take(PageSize + 1).ToListAsync(ct);
        var page = rows.Take(PageSize).ToList();
        var next = rows.Count > PageSize ? PostService.Cursor.Encode(page[^1].r.CreatedAt, page[^1].r.Id) : null;
        return new VideoResult<ItemsPage<VideoReportItem>>(new ItemsPage<VideoReportItem>(page.Select(x => new VideoReportItem(
            x.r.Id, x.r.TargetId, x.Title, VideoService.StatusName(x.Status), x.r.Reason, x.r.Note, x.r.CreatedAt)).ToList(), next));
    }

    public async Task<VideoResult<bool>> DismissReportAsync(Guid userId, Guid reportId, CancellationToken ct = default)
    {
        if (!(await publishing.ViewerAsync(userId, ct)).IsReviewer) return VideoError.NotModerator;
        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.ContentReports.Where(r => r.Id == reportId && r.TargetType == ReportTarget.Video && r.Status == ReportStatus.Open)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, ReportStatus.Dismissed).SetProperty(r => r.ResolvedAt, now).SetProperty(r => r.ResolvedById, userId), ct);
        if (changed == 0) return VideoError.ReportNotFound;
        audit.Record(userId, AuditActions.VideoReportDismissed, "report", reportId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new VideoResult<bool>(true);
    }
}
