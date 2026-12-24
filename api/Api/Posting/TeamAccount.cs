namespace Api.Posting;

/*
 * The "Community Team" system account that owns Community Team posts (SPEC.md Sprint 4). It is created
 * by the TeamAccount migration with a fixed id, no password and a lockout that never ends, so nobody can
 * sign in as it; password-reset links are never sent for it. Members never learn which Admin wrote a
 * team post: the audit log records that.
 */
public static class TeamAccount
{
    public static readonly Guid Id = new("7ea70000-0000-4000-8000-000000000001");
    public const string DisplayName = "Community Team";
    // .invalid is reserved and never delivers, so no email can reach it.
    public const string Email = "community-team@system.invalid";
}
