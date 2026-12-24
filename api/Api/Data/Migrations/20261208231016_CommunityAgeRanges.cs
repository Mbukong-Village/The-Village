using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208231016_CommunityAgeRanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "community_age_ranges",
            columns: table => new
            {
                community_id = table.Column<Guid>(type: "uuid", nullable: false),
                age_range_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_community_age_ranges", x => new { x.community_id, x.age_range_code });
                table.CheckConstraint("ck_community_age_ranges_age_range_code", "age_range_code IN ('expecting', '0-11m', '12-35m', '3-5y', '6-8y', '9-12y', '13-17y')");
                table.ForeignKey(
                    name: "fk_community_age_ranges_communities_community_id",
                    column: x => x.community_id,
                    principalTable: "communities",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_community_age_ranges_age_range_code",
            table: "community_age_ranges",
            column: "age_range_code");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "community_age_ranges");
    }
}
