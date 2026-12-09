namespace Api.Data.Entities;

// One Admin or Moderator action (SPEC.md "audit_log"). Never personal details: ids, role names and
// counts only, so the log can be kept and shown without exposing anyone.
public class AuditEntry
{
    public Guid Id { get; set; }
    /** Who did it; null once their account is deleted. */
    public Guid? ActorId { get; set; }
    /** What was done, e.g. "user.roles.changed" (see AuditActions). */
    public string Action { get; set; } = "";
    /** What it was done to, e.g. "user" and the user's id; both null for app-wide actions. */
    public string? TargetType { get; set; }
    public Guid? TargetId { get; set; }
    /** A small JSON object with the facts of the change (stored as jsonb). */
    public string Details { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }

    public User? Actor { get; set; }
}
