using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261223174444_VideoEngagement : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "comment_count",
            table: "videos",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "edited_at",
            table: "videos",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "like_count",
            table: "videos",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "view_count",
            table: "videos",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "video_comments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                video_id = table.Column<Guid>(type: "uuid", nullable: false),
                author_id = table.Column<Guid>(type: "uuid", nullable: false),
                body = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                like_count = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_video_comments", x => x.id);
                table.CheckConstraint("ck_video_comments_body", "char_length(btrim(body)) >= 1");
                table.ForeignKey(
                    name: "fk_video_comments_users_author_id",
                    column: x => x.author_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_video_comments_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "video_likes",
            columns: table => new
            {
                video_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_video_likes", x => new { x.video_id, x.user_id });
                table.ForeignKey(
                    name: "fk_video_likes_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_video_likes_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "video_views",
            columns: table => new
            {
                video_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                viewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_video_views", x => new { x.video_id, x.user_id });
                table.ForeignKey(
                    name: "fk_video_views_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_video_views_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "video_comment_likes",
            columns: table => new
            {
                comment_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_video_comment_likes", x => new { x.comment_id, x.user_id });
                table.ForeignKey(
                    name: "fk_video_comment_likes_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_video_comment_likes_video_comments_comment_id",
                    column: x => x.comment_id,
                    principalTable: "video_comments",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_videos_counts",
            table: "videos",
            sql: "like_count >= 0 AND comment_count >= 0 AND view_count >= 0");

        migrationBuilder.CreateIndex(
            name: "ix_video_comment_likes_user",
            table: "video_comment_likes",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_video_comments_author",
            table: "video_comments",
            columns: new[] { "author_id", "created_at" });

        migrationBuilder.CreateIndex(
            name: "ix_video_comments_thread",
            table: "video_comments",
            columns: new[] { "video_id", "created_at", "id" },
            filter: "deleted_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_video_likes_user",
            table: "video_likes",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_video_views_user",
            table: "video_views",
            column: "user_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "video_comment_likes");

        migrationBuilder.DropTable(
            name: "video_likes");

        migrationBuilder.DropTable(
            name: "video_views");

        migrationBuilder.DropTable(
            name: "video_comments");

        migrationBuilder.DropCheckConstraint(
            name: "ck_videos_counts",
            table: "videos");

        migrationBuilder.DropColumn(
            name: "comment_count",
            table: "videos");

        migrationBuilder.DropColumn(
            name: "edited_at",
            table: "videos");

        migrationBuilder.DropColumn(
            name: "like_count",
            table: "videos");

        migrationBuilder.DropColumn(
            name: "view_count",
            table: "videos");
    }
}
