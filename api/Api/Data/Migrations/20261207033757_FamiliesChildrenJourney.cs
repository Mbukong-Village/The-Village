using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261207033757_FamiliesChildrenJourney : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "child_profiles");

        migrationBuilder.CreateTable(
            name: "families",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_families", x => x.id);
                table.ForeignKey(
                    name: "fk_families_users_owner_user_id",
                    column: x => x.owner_user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "journey_stages",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                min_age_months = table.Column<int>(type: "integer", nullable: true),
                max_age_months = table.Column<int>(type: "integer", nullable: true),
                summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_journey_stages", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "children",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                family_id = table.Column<Guid>(type: "uuid", nullable: false),
                nickname = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                birth_year = table.Column<int>(type: "integer", nullable: false),
                birth_month = table.Column<int>(type: "integer", nullable: false),
                is_expecting = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_children", x => x.id);
                table.CheckConstraint("ck_children_birth_month", "birth_month BETWEEN 1 AND 12");
                table.ForeignKey(
                    name: "fk_children_families_family_id",
                    column: x => x.family_id,
                    principalTable: "families",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "journey_milestones",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                stage_id = table.Column<int>(type: "integer", nullable: false),
                title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_journey_milestones", x => x.id);
                table.ForeignKey(
                    name: "fk_journey_milestones_journey_stages_stage_id",
                    column: x => x.stage_id,
                    principalTable: "journey_stages",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "journey_stages",
            columns: new[] { "id", "max_age_months", "min_age_months", "name", "summary" },
            values: new object[,]
            {
                { 1, null, null, "Expecting", "[PLACEHOLDER] Summary of the Expecting stage." },
                { 2, 11, 0, "0–11 months", "[PLACEHOLDER] Summary of the 0–11 months stage." },
                { 3, 35, 12, "12–35 months", "[PLACEHOLDER] Summary of the 12–35 months stage." },
                { 4, 71, 36, "3–5 years", "[PLACEHOLDER] Summary of the 3–5 years stage." },
                { 5, 107, 72, "6–8 years", "[PLACEHOLDER] Summary of the 6–8 years stage." },
                { 6, 155, 108, "9–12 years", "[PLACEHOLDER] Summary of the 9–12 years stage." },
                { 7, 215, 156, "13–17 years", "[PLACEHOLDER] Summary of the 13–17 years stage." }
            });

        migrationBuilder.InsertData(
            table: "journey_milestones",
            columns: new[] { "id", "description", "stage_id", "title" },
            values: new object[,]
            {
                { 11, "[PLACEHOLDER] Short description of milestone 1 for the Expecting stage.", 1, "[PLACEHOLDER] Expecting milestone 1" },
                { 12, "[PLACEHOLDER] Short description of milestone 2 for the Expecting stage.", 1, "[PLACEHOLDER] Expecting milestone 2" },
                { 13, "[PLACEHOLDER] Short description of milestone 3 for the Expecting stage.", 1, "[PLACEHOLDER] Expecting milestone 3" },
                { 21, "[PLACEHOLDER] Short description of milestone 1 for the 0–11 months stage.", 2, "[PLACEHOLDER] 0–11 months milestone 1" },
                { 22, "[PLACEHOLDER] Short description of milestone 2 for the 0–11 months stage.", 2, "[PLACEHOLDER] 0–11 months milestone 2" },
                { 23, "[PLACEHOLDER] Short description of milestone 3 for the 0–11 months stage.", 2, "[PLACEHOLDER] 0–11 months milestone 3" },
                { 31, "[PLACEHOLDER] Short description of milestone 1 for the 12–35 months stage.", 3, "[PLACEHOLDER] 12–35 months milestone 1" },
                { 32, "[PLACEHOLDER] Short description of milestone 2 for the 12–35 months stage.", 3, "[PLACEHOLDER] 12–35 months milestone 2" },
                { 33, "[PLACEHOLDER] Short description of milestone 3 for the 12–35 months stage.", 3, "[PLACEHOLDER] 12–35 months milestone 3" },
                { 41, "[PLACEHOLDER] Short description of milestone 1 for the 3–5 years stage.", 4, "[PLACEHOLDER] 3–5 years milestone 1" },
                { 42, "[PLACEHOLDER] Short description of milestone 2 for the 3–5 years stage.", 4, "[PLACEHOLDER] 3–5 years milestone 2" },
                { 43, "[PLACEHOLDER] Short description of milestone 3 for the 3–5 years stage.", 4, "[PLACEHOLDER] 3–5 years milestone 3" },
                { 51, "[PLACEHOLDER] Short description of milestone 1 for the 6–8 years stage.", 5, "[PLACEHOLDER] 6–8 years milestone 1" },
                { 52, "[PLACEHOLDER] Short description of milestone 2 for the 6–8 years stage.", 5, "[PLACEHOLDER] 6–8 years milestone 2" },
                { 53, "[PLACEHOLDER] Short description of milestone 3 for the 6–8 years stage.", 5, "[PLACEHOLDER] 6–8 years milestone 3" },
                { 61, "[PLACEHOLDER] Short description of milestone 1 for the 9–12 years stage.", 6, "[PLACEHOLDER] 9–12 years milestone 1" },
                { 62, "[PLACEHOLDER] Short description of milestone 2 for the 9–12 years stage.", 6, "[PLACEHOLDER] 9–12 years milestone 2" },
                { 63, "[PLACEHOLDER] Short description of milestone 3 for the 9–12 years stage.", 6, "[PLACEHOLDER] 9–12 years milestone 3" },
                { 71, "[PLACEHOLDER] Short description of milestone 1 for the 13–17 years stage.", 7, "[PLACEHOLDER] 13–17 years milestone 1" },
                { 72, "[PLACEHOLDER] Short description of milestone 2 for the 13–17 years stage.", 7, "[PLACEHOLDER] 13–17 years milestone 2" },
                { 73, "[PLACEHOLDER] Short description of milestone 3 for the 13–17 years stage.", 7, "[PLACEHOLDER] 13–17 years milestone 3" }
            });

        migrationBuilder.CreateIndex(
            name: "ix_children_family_id",
            table: "children",
            column: "family_id");

        migrationBuilder.CreateIndex(
            name: "ix_families_owner_user_id",
            table: "families",
            column: "owner_user_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_journey_milestones_stage_id",
            table: "journey_milestones",
            column: "stage_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "children");

        migrationBuilder.DropTable(
            name: "journey_milestones");

        migrationBuilder.DropTable(
            name: "families");

        migrationBuilder.DropTable(
            name: "journey_stages");

        migrationBuilder.CreateTable(
            name: "child_profiles",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                parent_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                avatar_url = table.Column<string>(type: "text", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                date_of_birth = table.Column<DateOnly>(type: "date", nullable: false),
                display_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                kept_after_10_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_child_profiles", x => x.id);
                table.ForeignKey(
                    name: "fk_child_profiles_users_parent_user_id",
                    column: x => x.parent_user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_child_profiles_parent_user_id",
            table: "child_profiles",
            column: "parent_user_id");
    }
}
