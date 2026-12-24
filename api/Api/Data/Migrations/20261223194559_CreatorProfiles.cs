using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261223194559_CreatorProfiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "creator_profiles",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                bio = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                bio_pending_review = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_creator_profiles", x => x.user_id);
                table.CheckConstraint("ck_creator_profiles_bio", "bio IS NULL OR char_length(btrim(bio)) BETWEEN 1 AND 200");
                table.CheckConstraint("ck_creator_profiles_pending", "NOT bio_pending_review OR bio IS NOT NULL");
                table.ForeignKey(
                    name: "fk_creator_profiles_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "pending_provider_deletions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                provider_video_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                attempts = table.Column<int>(type: "integer", nullable: false),
                last_tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_pending_provider_deletions", x => x.id);
                table.CheckConstraint("ck_pending_provider_deletions_attempts", "attempts >= 0");
            });

        migrationBuilder.CreateIndex(
            name: "ix_pending_provider_deletions_provider_video_id",
            table: "pending_provider_deletions",
            column: "provider_video_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "creator_profiles");

        migrationBuilder.DropTable(
            name: "pending_provider_deletions");
    }
}
