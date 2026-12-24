namespace Api.Accounts;

/*
 * The "Former member" system account. When someone deletes their account, the posts and comments they
 * published stay and are handed to this account, so conversations stay readable without their name
 * (SPEC.md "Account deletion and data export", Q16). Like TeamAccount it is created by a migration with
 * a fixed id, no password and a lockout that never ends, so nobody can sign in as it, and no
 * password-reset link is ever sent for it. Nobody can block it: that would hide every former member.
 */
public static class FormerMember
{
    public static readonly Guid Id = new("f0e00000-0000-4000-8000-000000000001");
    public const string DisplayName = "Former member";
    // .invalid is reserved and never delivers, so no email can reach it.
    public const string Email = "former-member@system.invalid";
}
