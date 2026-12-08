using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208222450_Communities : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "communities",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                key = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                month_number = table.Column<int>(type: "integer", nullable: true),
                sort_order = table.Column<int>(type: "integer", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_communities", x => x.id);
                table.ForeignKey(
                    name: "fk_communities_users_created_by_user_id",
                    column: x => x.created_by_user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "scheduled_job_runs",
            columns: table => new
            {
                job_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                last_completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_scheduled_job_runs", x => x.job_name);
            });

        migrationBuilder.CreateTable(
            name: "cohort_move_events",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_community_id = table.Column<Guid>(type: "uuid", nullable: true),
                to_community_id = table.Column<Guid>(type: "uuid", nullable: true),
                moved_on = table.Column<DateOnly>(type: "date", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_cohort_move_events", x => x.id);
                table.ForeignKey(
                    name: "fk_cohort_move_events_communities_from_community_id",
                    column: x => x.from_community_id,
                    principalTable: "communities",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_cohort_move_events_communities_to_community_id",
                    column: x => x.to_community_id,
                    principalTable: "communities",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_cohort_move_events_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "community_memberships",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                community_id = table.Column<Guid>(type: "uuid", nullable: false),
                joined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                left_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                opted_out = table.Column<bool>(type: "boolean", nullable: false),
                source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_community_memberships", x => x.id);
                table.ForeignKey(
                    name: "fk_community_memberships_communities_community_id",
                    column: x => x.community_id,
                    principalTable: "communities",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_community_memberships_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_cohort_move_events_from_community_id",
            table: "cohort_move_events",
            column: "from_community_id");

        migrationBuilder.CreateIndex(
            name: "ix_cohort_move_events_to_community_id",
            table: "cohort_move_events",
            column: "to_community_id");

        migrationBuilder.CreateIndex(
            name: "ix_cohort_move_events_user_id_moved_on",
            table: "cohort_move_events",
            columns: new[] { "user_id", "moved_on" });

        migrationBuilder.CreateIndex(
            name: "ix_communities_created_by_user_id",
            table: "communities",
            column: "created_by_user_id");

        migrationBuilder.CreateIndex(
            name: "ix_communities_key",
            table: "communities",
            column: "key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_communities_kind_sort_order",
            table: "communities",
            columns: new[] { "kind", "sort_order" });

        migrationBuilder.CreateIndex(
            name: "ix_community_memberships_community_id",
            table: "community_memberships",
            column: "community_id");

        migrationBuilder.CreateIndex(
            name: "ix_community_memberships_user_id_community_id",
            table: "community_memberships",
            columns: new[] { "user_id", "community_id" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "cohort_move_events");

        migrationBuilder.DropTable(
            name: "community_memberships");

        migrationBuilder.DropTable(
            name: "scheduled_job_runs");

        migrationBuilder.DropTable(
            name: "communities");
    }
}
