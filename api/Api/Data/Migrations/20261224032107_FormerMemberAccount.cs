using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261224032107_FormerMemberAccount : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The "Former member" system account (Accounts/FormerMember.cs): deleted accounts' published posts
        // and comments are handed to it. No password and a lockout that never ends, so nobody can sign in
        // as it. Profiles need a date of birth: a fixed placeholder.
        migrationBuilder.Sql("""
            INSERT INTO users (id, status, created_at, updated_at, user_name, normalized_user_name, email,
                normalized_email, email_confirmed, password_hash, security_stamp, concurrency_stamp,
                phone_number_confirmed, two_factor_enabled, lockout_end, lockout_enabled, access_failed_count)
            VALUES ('f0e00000-0000-4000-8000-000000000001', 'Active', '2026-12-24T00:00:00Z', '2026-12-24T00:00:00Z',
                'former-member@system.invalid', 'FORMER-MEMBER@SYSTEM.INVALID',
                'former-member@system.invalid', 'FORMER-MEMBER@SYSTEM.INVALID', false, NULL,
                'F0E00000FORMERMEMBERSTAMP', 'f0e00000-0000-4000-8000-0000000000cc',
                false, false, '9999-12-31T00:00:00Z', true, 0)
            ON CONFLICT (id) DO NOTHING;

            INSERT INTO profiles (user_id, display_name, date_of_birth, created_at, updated_at)
            VALUES ('f0e00000-0000-4000-8000-000000000001', 'Former member', '2000-01-01',
                '2026-12-24T00:00:00Z', '2026-12-24T00:00:00Z')
            ON CONFLICT (user_id) DO NOTHING;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Removes the posts and comments handed to it too (author_id cascades).
        migrationBuilder.Sql("DELETE FROM users WHERE id = 'f0e00000-0000-4000-8000-000000000001';");
    }
}
