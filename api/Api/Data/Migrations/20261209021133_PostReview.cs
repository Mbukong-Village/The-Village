using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261209021133_PostReview : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "flagged_by_screening",
            table: "posts",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "rejection_reason",
            table: "posts",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "reviewed_at",
            table: "posts",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "reviewed_by_id",
            table: "posts",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "submitted_at",
            table: "posts",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_posts_review_queue",
            table: "posts",
            columns: new[] { "submitted_at", "id" },
            filter: "status = 'Pending' AND deleted_at IS NULL");
    
            // Posts already waiting for review were held by screening: queue them from when they were last saved.
            migrationBuilder.Sql("""
                UPDATE posts SET submitted_at = coalesce(edited_at, created_at), flagged_by_screening = true
                WHERE status = 'Pending';
                """);
        }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_posts_review_queue",
            table: "posts");

        migrationBuilder.DropColumn(
            name: "flagged_by_screening",
            table: "posts");

        migrationBuilder.DropColumn(
            name: "rejection_reason",
            table: "posts");

        migrationBuilder.DropColumn(
            name: "reviewed_at",
            table: "posts");

        migrationBuilder.DropColumn(
            name: "reviewed_by_id",
            table: "posts");

        migrationBuilder.DropColumn(
            name: "submitted_at",
            table: "posts");
    }
}
