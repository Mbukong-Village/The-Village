using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261209003128_Posting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "content_reports",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                target_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                target_id = table.Column<Guid>(type: "uuid", nullable: false),
                reporter_id = table.Column<Guid>(type: "uuid", nullable: true),
                reason = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_content_reports", x => x.id);
                table.ForeignKey(
                    name: "fk_content_reports_users_reporter_id",
                    column: x => x.reporter_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "house_rules",
            columns: table => new
            {
                version = table.Column<int>(type: "integer", nullable: false),
                text = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_house_rules", x => x.version);
            });

        migrationBuilder.CreateTable(
            name: "posts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                community_id = table.Column<Guid>(type: "uuid", nullable: false),
                author_id = table.Column<Guid>(type: "uuid", nullable: false),
                body = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                locked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                like_count = table.Column<int>(type: "integer", nullable: false),
                comment_count = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_posts", x => x.id);
                table.CheckConstraint("ck_posts_body", "char_length(btrim(body)) >= 1");
                table.CheckConstraint("ck_posts_counts", "like_count >= 0 AND comment_count >= 0");
                table.ForeignKey(
                    name: "fk_posts_communities_community_id",
                    column: x => x.community_id,
                    principalTable: "communities",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_posts_users_author_id",
                    column: x => x.author_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "user_blocks",
            columns: table => new
            {
                blocker_id = table.Column<Guid>(type: "uuid", nullable: false),
                blocked_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_user_blocks", x => new { x.blocker_id, x.blocked_id });
                table.CheckConstraint("ck_user_blocks_not_self", "blocker_id <> blocked_id");
                table.ForeignKey(
                    name: "fk_user_blocks_users_blocked_id",
                    column: x => x.blocked_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_user_blocks_users_blocker_id",
                    column: x => x.blocker_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "house_rules_acceptances",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_house_rules_acceptances", x => new { x.user_id, x.version });
                table.ForeignKey(
                    name: "fk_house_rules_acceptances_house_rules_version",
                    column: x => x.version,
                    principalTable: "house_rules",
                    principalColumn: "version",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_house_rules_acceptances_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "post_comments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                post_id = table.Column<Guid>(type: "uuid", nullable: false),
                author_id = table.Column<Guid>(type: "uuid", nullable: false),
                body = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_post_comments", x => x.id);
                table.CheckConstraint("ck_post_comments_body", "char_length(btrim(body)) >= 1");
                table.ForeignKey(
                    name: "fk_post_comments_posts_post_id",
                    column: x => x.post_id,
                    principalTable: "posts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_post_comments_users_author_id",
                    column: x => x.author_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "post_likes",
            columns: table => new
            {
                post_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_post_likes", x => new { x.post_id, x.user_id });
                table.ForeignKey(
                    name: "fk_post_likes_posts_post_id",
                    column: x => x.post_id,
                    principalTable: "posts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_post_likes_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "house_rules",
            columns: new[] { "version", "published_at", "text" },
            values: new object[] { 1, new DateTimeOffset(new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "[PLACEHOLDER] House rules: be kind, keep it about parenting, and never share a child's personal details." });

        migrationBuilder.CreateIndex(
            name: "ix_content_reports_open",
            table: "content_reports",
            columns: new[] { "target_type", "target_id" },
            filter: "status = 'Open'");

        migrationBuilder.CreateIndex(
            name: "ix_content_reports_reporter_id",
            table: "content_reports",
            column: "reporter_id");

        migrationBuilder.CreateIndex(
            name: "ix_house_rules_acceptances_version",
            table: "house_rules_acceptances",
            column: "version");

        migrationBuilder.CreateIndex(
            name: "ix_post_comments_author_id",
            table: "post_comments",
            column: "author_id");

        migrationBuilder.CreateIndex(
            name: "ix_post_comments_deleted",
            table: "post_comments",
            column: "deleted_at",
            filter: "deleted_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_post_comments_thread",
            table: "post_comments",
            columns: new[] { "post_id", "created_at", "id" },
            filter: "deleted_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_post_likes_user_id",
            table: "post_likes",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_posts_author_id",
            table: "posts",
            column: "author_id");

        migrationBuilder.CreateIndex(
            name: "ix_posts_deleted",
            table: "posts",
            column: "deleted_at",
            filter: "deleted_at IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_posts_feed",
            table: "posts",
            columns: new[] { "community_id", "created_at", "id" },
            descending: new[] { false, true, true },
            filter: "deleted_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_user_blocks_blocked_id",
            table: "user_blocks",
            column: "blocked_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "content_reports");

        migrationBuilder.DropTable(
            name: "house_rules_acceptances");

        migrationBuilder.DropTable(
            name: "post_comments");

        migrationBuilder.DropTable(
            name: "post_likes");

        migrationBuilder.DropTable(
            name: "user_blocks");

        migrationBuilder.DropTable(
            name: "house_rules");

        migrationBuilder.DropTable(
            name: "posts");
    }
}
