using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261223165239_Videos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "note",
            table: "content_reports",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "resolved_at",
            table: "content_reports",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "resolved_by_id",
            table: "content_reports",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "videos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                uploader_id = table.Column<Guid>(type: "uuid", nullable: false),
                community_id = table.Column<Guid>(type: "uuid", nullable: false),
                provider_video_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                title = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                content_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                declared_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                size_bytes = table.Column<long>(type: "bigint", nullable: true),
                duration_seconds = table.Column<double>(type: "double precision", nullable: true),
                thumbnail_file_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                failure_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                upload_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                provider_deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                flagged_by_screening = table.Column<bool>(type: "boolean", nullable: false),
                reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                reviewed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                rejection_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                is_kid_safe = table.Column<bool>(type: "boolean", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_videos", x => x.id);
                table.CheckConstraint("ck_videos_title", "char_length(btrim(title)) >= 1");
                table.ForeignKey(
                    name: "fk_videos_communities_community_id",
                    column: x => x.community_id,
                    principalTable: "communities",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_videos_users_reviewed_by_id",
                    column: x => x.reviewed_by_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_videos_users_uploader_id",
                    column: x => x.uploader_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "notifications",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                video_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_notifications", x => x.id);
                table.ForeignKey(
                    name: "fk_notifications_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_notifications_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "rights_declarations",
            columns: table => new
            {
                video_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                declaration_version = table.Column<int>(type: "integer", nullable: false),
                accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_rights_declarations", x => x.video_id);
                table.CheckConstraint("ck_rights_declarations_version", "declaration_version >= 1");
                table.ForeignKey(
                    name: "fk_rights_declarations_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_rights_declarations_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "video_removals",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                video_id = table.Column<Guid>(type: "uuid", nullable: false),
                removed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                uploader_id = table.Column<Guid>(type: "uuid", nullable: false),
                community_id = table.Column<Guid>(type: "uuid", nullable: false),
                title = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                restored_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                restored_by_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_video_removals", x => x.id);
                table.CheckConstraint("ck_video_removals_other_note", "reason <> 'Other' OR (note IS NOT NULL AND char_length(btrim(note)) >= 1)");
                table.ForeignKey(
                    name: "fk_video_removals_users_removed_by_id",
                    column: x => x.removed_by_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_video_removals_users_restored_by_id",
                    column: x => x.restored_by_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_video_removals_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "video_reviews",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                video_id = table.Column<Guid>(type: "uuid", nullable: false),
                reviewer_id = table.Column<Guid>(type: "uuid", nullable: true),
                decision = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                kid_safe = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_video_reviews", x => x.id);
                table.CheckConstraint("ck_video_reviews_kid_safe", "decision = 'Approved' OR NOT kid_safe");
                table.CheckConstraint("ck_video_reviews_other_note", "reason IS DISTINCT FROM 'Other' OR (note IS NOT NULL AND char_length(btrim(note)) >= 1)");
                table.CheckConstraint("ck_video_reviews_reason", "(decision = 'Rejected') = (reason IS NOT NULL)");
                table.ForeignKey(
                    name: "fk_video_reviews_users_reviewer_id",
                    column: x => x.reviewer_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_video_reviews_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "roles",
            columns: new[] { "id", "concurrency_stamp", "description", "name", "normalized_name" },
            values: new object[] { new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000006"), "0b6f1a7e-1c1e-4d2a-9a01-000000000006", "Badge granted by an Admin; can upload up to 10 videos a day", "Creator", "CREATOR" });

        migrationBuilder.CreateIndex(
            name: "ix_content_reports_once",
            table: "content_reports",
            columns: new[] { "target_type", "target_id", "reporter_id" },
            unique: true,
            filter: "reporter_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_content_reports_resolved_by_id",
            table: "content_reports",
            column: "resolved_by_id");

        migrationBuilder.CreateIndex(
            name: "ix_notifications_unread",
            table: "notifications",
            column: "user_id",
            filter: "read_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_notifications_user",
            table: "notifications",
            columns: new[] { "user_id", "created_at" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_notifications_video_id",
            table: "notifications",
            column: "video_id");

        migrationBuilder.CreateIndex(
            name: "ix_rights_declarations_user",
            table: "rights_declarations",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_video_removals_active",
            table: "video_removals",
            column: "video_id",
            unique: true,
            filter: "restored_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_video_removals_removed_by_id",
            table: "video_removals",
            column: "removed_by_id");

        migrationBuilder.CreateIndex(
            name: "ix_video_removals_restored_by_id",
            table: "video_removals",
            column: "restored_by_id");

        migrationBuilder.CreateIndex(
            name: "ix_video_reviews_reviewer_id",
            table: "video_reviews",
            column: "reviewer_id");

        migrationBuilder.CreateIndex(
            name: "ix_video_reviews_video",
            table: "video_reviews",
            columns: new[] { "video_id", "created_at" });

        migrationBuilder.CreateIndex(
            name: "ix_videos_community_published",
            table: "videos",
            columns: new[] { "community_id", "published_at" },
            descending: new[] { false, true },
            filter: "status = 'Published' AND deleted_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_videos_expiry",
            table: "videos",
            columns: new[] { "status", "upload_expires_at" });

        migrationBuilder.CreateIndex(
            name: "ix_videos_provider_cleanup",
            table: "videos",
            column: "id",
            filter: "provider_deleted_at IS NULL AND (deleted_at IS NOT NULL OR failure_code IS NOT NULL)");

        migrationBuilder.CreateIndex(
            name: "ix_videos_provider_video_id",
            table: "videos",
            column: "provider_video_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_videos_review_queue",
            table: "videos",
            columns: new[] { "submitted_at", "id" },
            filter: "status = 'PendingReview' AND deleted_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_videos_reviewed_by_id",
            table: "videos",
            column: "reviewed_by_id");

        migrationBuilder.CreateIndex(
            name: "ix_videos_unfinished",
            table: "videos",
            column: "created_at",
            filter: "status IN ('Draft', 'Uploaded', 'Processing') AND deleted_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_videos_uploader",
            table: "videos",
            columns: new[] { "uploader_id", "created_at" },
            descending: new[] { false, true });

        migrationBuilder.AddForeignKey(
            name: "fk_content_reports_users_resolved_by_id",
            table: "content_reports",
            column: "resolved_by_id",
            principalTable: "users",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_content_reports_users_resolved_by_id",
            table: "content_reports");

        migrationBuilder.DropTable(
            name: "notifications");

        migrationBuilder.DropTable(
            name: "rights_declarations");

        migrationBuilder.DropTable(
            name: "video_removals");

        migrationBuilder.DropTable(
            name: "video_reviews");

        migrationBuilder.DropTable(
            name: "videos");

        migrationBuilder.DropIndex(
            name: "ix_content_reports_once",
            table: "content_reports");

        migrationBuilder.DropIndex(
            name: "ix_content_reports_resolved_by_id",
            table: "content_reports");

        migrationBuilder.DeleteData(
            table: "roles",
            keyColumn: "id",
            keyValue: new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000006"));

        migrationBuilder.DropColumn(
            name: "note",
            table: "content_reports");

        migrationBuilder.DropColumn(
            name: "resolved_at",
            table: "content_reports");

        migrationBuilder.DropColumn(
            name: "resolved_by_id",
            table: "content_reports");
    }
}
