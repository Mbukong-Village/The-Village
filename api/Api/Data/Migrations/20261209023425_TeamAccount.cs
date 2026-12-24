using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261209023425_TeamAccount : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The Community Team system account (Posting/TeamAccount.cs). No password and a lockout that
        // never ends, so nobody can sign in as it. Profiles need a date of birth: a fixed placeholder.
        migrationBuilder.Sql("""
            INSERT INTO users (id, status, created_at, updated_at, user_name, normalized_user_name, email,
                normalized_email, email_confirmed, password_hash, security_stamp, concurrency_stamp,
                phone_number_confirmed, two_factor_enabled, lockout_end, lockout_enabled, access_failed_count)
            VALUES ('7ea70000-0000-4000-8000-000000000001', 'Active', '2026-12-09T00:00:00Z', '2026-12-09T00:00:00Z',
                'community-team@system.invalid', 'COMMUNITY-TEAM@SYSTEM.INVALID',
                'community-team@system.invalid', 'COMMUNITY-TEAM@SYSTEM.INVALID', false, NULL,
                '7EA70000TEAMACCOUNTSTAMP', '7ea70000-0000-4000-8000-0000000000cc',
                false, false, '9999-12-31T00:00:00Z', true, 0)
            ON CONFLICT (id) DO NOTHING;

            INSERT INTO profiles (user_id, display_name, date_of_birth, created_at, updated_at)
            VALUES ('7ea70000-0000-4000-8000-000000000001', 'Community Team', '2000-01-01',
                '2026-12-09T00:00:00Z', '2026-12-09T00:00:00Z')
            ON CONFLICT (user_id) DO NOTHING;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Removes its posts too (posts.author_id cascades).
        migrationBuilder.Sql("DELETE FROM users WHERE id = '7ea70000-0000-4000-8000-000000000001';");
    }
}
