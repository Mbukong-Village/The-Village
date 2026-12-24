using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261224020140_PostPictures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_posts_body",
            table: "posts");

        migrationBuilder.DropCheckConstraint(
            name: "ck_post_comments_body",
            table: "post_comments");

        migrationBuilder.AddColumn<int>(
            name: "image_count",
            table: "posts",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<bool>(
            name: "flagged_by_screening",
            table: "post_comments",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "image_count",
            table: "post_comments",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "rejection_reason",
            table: "post_comments",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "reviewed_at",
            table: "post_comments",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "reviewed_by_id",
            table: "post_comments",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "submitted_at",
            table: "post_comments",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "content_images",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                uploader_id = table.Column<Guid>(type: "uuid", nullable: false),
                post_id = table.Column<Guid>(type: "uuid", nullable: true),
                comment_id = table.Column<Guid>(type: "uuid", nullable: true),
                position = table.Column<int>(type: "integer", nullable: false),
                width = table.Column<int>(type: "integer", nullable: false),
                height = table.Column<int>(type: "integer", nullable: false),
                thumbnail_width = table.Column<int>(type: "integer", nullable: false),
                thumbnail_height = table.Column<int>(type: "integer", nullable: false),
                bytes = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                attached_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                declared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_content_images", x => x.id);
                table.CheckConstraint("ck_content_images_one_owner", "post_id IS NULL OR comment_id IS NULL");
                table.CheckConstraint("ck_content_images_position", "position BETWEEN 0 AND 3");
                table.ForeignKey(
                    name: "fk_content_images_post_comments_comment_id",
                    column: x => x.comment_id,
                    principalTable: "post_comments",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_content_images_posts_post_id",
                    column: x => x.post_id,
                    principalTable: "posts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_content_images_users_uploader_id",
                    column: x => x.uploader_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_posts_body",
            table: "posts",
            sql: "char_length(btrim(body)) >= 1 OR image_count > 0");

        migrationBuilder.AddCheckConstraint(
            name: "ck_posts_image_count",
            table: "posts",
            sql: "image_count BETWEEN 0 AND 4");

        migrationBuilder.CreateIndex(
            name: "ix_post_comments_review_queue",
            table: "post_comments",
            columns: new[] { "submitted_at", "id" },
            filter: "status = 'Pending' AND deleted_at IS NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_post_comments_body",
            table: "post_comments",
            sql: "char_length(btrim(body)) >= 1 OR image_count > 0");

        migrationBuilder.AddCheckConstraint(
            name: "ck_post_comments_image_count",
            table: "post_comments",
            sql: "image_count BETWEEN 0 AND 1");

        migrationBuilder.CreateIndex(
            name: "ix_content_images_comment",
            table: "content_images",
            column: "comment_id",
            filter: "comment_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_content_images_post",
            table: "content_images",
            columns: new[] { "post_id", "position" },
            filter: "post_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_content_images_unattached",
            table: "content_images",
            column: "created_at",
            filter: "post_id IS NULL AND comment_id IS NULL AND removed_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_content_images_uploader",
            table: "content_images",
            columns: new[] { "uploader_id", "created_at" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "content_images");

        migrationBuilder.DropCheckConstraint(
            name: "ck_posts_body",
            table: "posts");

        migrationBuilder.DropCheckConstraint(
            name: "ck_posts_image_count",
            table: "posts");

        migrationBuilder.DropIndex(
            name: "ix_post_comments_review_queue",
            table: "post_comments");

        migrationBuilder.DropCheckConstraint(
            name: "ck_post_comments_body",
            table: "post_comments");

        migrationBuilder.DropCheckConstraint(
            name: "ck_post_comments_image_count",
            table: "post_comments");

        migrationBuilder.DropColumn(
            name: "image_count",
            table: "posts");

        migrationBuilder.DropColumn(
            name: "flagged_by_screening",
            table: "post_comments");

        migrationBuilder.DropColumn(
            name: "image_count",
            table: "post_comments");

        migrationBuilder.DropColumn(
            name: "rejection_reason",
            table: "post_comments");

        migrationBuilder.DropColumn(
            name: "reviewed_at",
            table: "post_comments");

        migrationBuilder.DropColumn(
            name: "reviewed_by_id",
            table: "post_comments");

        migrationBuilder.DropColumn(
            name: "submitted_at",
            table: "post_comments");

        migrationBuilder.AddCheckConstraint(
            name: "ck_posts_body",
            table: "posts",
            sql: "char_length(btrim(body)) >= 1");

        migrationBuilder.AddCheckConstraint(
            name: "ck_post_comments_body",
            table: "post_comments",
            sql: "char_length(btrim(body)) >= 1");
    }
}
