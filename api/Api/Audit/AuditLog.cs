using System.Text.Json;
using Api.Data;
using Api.Data.Entities;

namespace Api.Audit;

/** The actions recorded in audit_log. Names are "thing.verb" so they sort and filter well. */
public static class AuditActions
{
    public const string UserRolesChanged = "user.roles.changed";
    public const string CohortsReconcileRun = "cohorts.reconcile.run";
    public const string PostApproved = "post.approved";
    public const string PostRejected = "post.rejected";
    public const string TeamPostPublished = "post.team.published";
    public const string StarterPostsSeeded = "posts.starter.seeded";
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
