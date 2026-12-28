using System.Text.Json;
using Api.Data;
using Api.Data.Entities;

namespace Api.Audit;

/** The actions recorded in audit_log. Names are "thing.verb" so they sort and filter well. */
public static class AuditActions
{
    public const string UserRolesChanged = "user.roles.changed";
    public const string UserDeleted = "user.deleted";
    public const string RoleRequestRejected = "user.role_request.rejected";
    public const string UserSuspended = "moderation.user.suspended";
    public const string UserSuspensionLifted = "moderation.user.lifted";
    public const string PasswordResetSent = "user.password_reset.sent";
    public const string CohortsReconcileRun = "cohorts.reconcile.run";
    public const string PostApproved = "post.approved";
    public const string PostRejected = "post.rejected";
    public const string CommentApproved = "comment.approved";
    public const string CommentRejected = "comment.rejected";
    public const string TeamPostPublished = "post.team.published";
    public const string StarterPostsSeeded = "posts.starter.seeded";
    public const string VideoProcessed = "video.processed";
    public const string VideoApproved = "video.approved";
    public const string VideoRejected = "video.rejected";
    public const string VideoDeleted = "video.deleted";
    public const string VideoEdited = "video.edited";
    public const string VideoTimedOut = "video.timed_out";
    public const string SessionCreated = "session.created";
    public const string SessionChanged = "session.changed";
    public const string SessionCancelled = "session.cancelled";
    public const string KidsZonePinSet = "kids_zone.pin_set";
    public const string KidsZonePinLocked = "kids_zone.pin_locked";
    public const string VideoRemoved = "video.removed";
    public const string VideoRestored = "video.restored";
    public const string VideoReportDismissed = "video.report.dismissed";
    public const string CreatorGranted = "user.creator.granted";
    public const string CreatorRemoved = "user.creator.removed";
    public const string ReviewQueueStale = "videos.review_queue.stale";
}

/*
 * Records Admin and Moderator actions in audit_log. Record() only adds the entry to the DbContext, so
 * it is saved by the same SaveChanges (or transaction) as the action itself: if the action fails, no
 * entry is written, and an action is never saved without its entry. Details must not hold personal
 * details (no emails, names, nicknames, post or comment text): ids, role names and counts only.
 */
public class AuditLog(AppDbContext db, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public AuditEntry Record(Guid? actorId, string action, string? targetType = null, Guid? targetId = null, object? details = null)
    {
        var entry = new AuditEntry
        {
            Id = Guid.NewGuid(),
            ActorId = actorId,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Details = JsonSerializer.Serialize(details ?? new { }, Json),
            CreatedAt = time.GetUtcNow(),
        };
        db.AuditLog.Add(entry);
        return entry;
    }
}
