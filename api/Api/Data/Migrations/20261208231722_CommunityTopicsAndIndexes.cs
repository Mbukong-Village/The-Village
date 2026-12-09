using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208231722_CommunityTopicsAndIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

        migrationBuilder.InsertData(
            table: "communities",
            columns: new[] { "id", "archived_at", "created_at", "created_by_user_id", "description", "is_active", "key", "kind", "month_number", "name", "sort_order" },
            values: new object[,]
            {
                { new Guid("7e57c0de-0000-4000-8000-000000000001"), null, new DateTimeOffset(new DateTime(2026, 12, 8, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "[PLACEHOLDER] Naps, night waking, routines and getting some rest yourself.", true, null, "Topic", null, "Sleep", 1 },
                { new Guid("7e57c0de-0000-4000-8000-000000000002"), null, new DateTimeOffset(new DateTime(2026, 12, 8, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "[PLACEHOLDER] Breast, bottle, first foods and fussy eaters.", true, null, "Topic", null, "Feeding and Nutrition", 2 },
                { new Guid("7e57c0de-0000-4000-8000-000000000003"), null, new DateTimeOffset(new DateTime(2026, 12, 8, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "[PLACEHOLDER] Getting ready, accidents and what worked for other families.", true, null, "Topic", null, "Potty Training", 3 },
                { new Guid("7e57c0de-0000-4000-8000-000000000004"), null, new DateTimeOffset(new DateTime(2026, 12, 8, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "[PLACEHOLDER] Childcare, going back to work and balancing it all.", true, null, "Topic", null, "Working Parents", 4 },
                { new Guid("7e57c0de-0000-4000-8000-000000000005"), null, new DateTimeOffset(new DateTime(2026, 12, 8, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "[PLACEHOLDER] Getting ready for school and the first year.", true, null, "Topic", null, "Starting School", 5 },
                { new Guid("7e57c0de-0000-4000-8000-000000000006"), null, new DateTimeOffset(new DateTime(2026, 12, 8, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "[PLACEHOLDER] Phones, tablets and TV: how much, when and what.", true, null, "Topic", null, "Screen Time", 6 },
                { new Guid("7e57c0de-0000-4000-8000-000000000007"), null, new DateTimeOffset(new DateTime(2026, 12, 8, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "[PLACEHOLDER] Everyday health questions, checkups and growing well.", true, null, "Topic", null, "Health and Wellbeing", 7 },
                { new Guid("7e57c0de-0000-4000-8000-000000000008"), null, new DateTimeOffset(new DateTime(2026, 12, 8, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "[PLACEHOLDER] Looking after yourself while you look after them.", true, null, "Topic", null, "Parent Self-care", 8 }
            });

        migrationBuilder.InsertData(
            table: "community_age_ranges",
            columns: new[] { "age_range_code", "community_id" },
            values: new object[,]
            {
                { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000001") },
                { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000001") },
                { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000001") },
                { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000001") },
                { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000002") },
                { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000002") },
                { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000002") },
                { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000002") },
                { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000003") },
                { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000003") },
                { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000004") },
                { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000004") },
                { "13-17y", new Guid("7e57c0de-0000-4000-8000-000000000004") },
                { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000004") },
                { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000004") },
                { "9-12y", new Guid("7e57c0de-0000-4000-8000-000000000004") },
                { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000004") },
                { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000005") },
                { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000005") },
                { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000006") },
                { "13-17y", new Guid("7e57c0de-0000-4000-8000-000000000006") },
                { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000006") },
                { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000006") },
                { "9-12y", new Guid("7e57c0de-0000-4000-8000-000000000006") },
                { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000007") },
                { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000007") },
                { "13-17y", new Guid("7e57c0de-0000-4000-8000-000000000007") },
                { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000007") },
                { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000007") },
                { "9-12y", new Guid("7e57c0de-0000-4000-8000-000000000007") },
                { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000007") },
                { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000008") },
                { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000008") },
                { "13-17y", new Guid("7e57c0de-0000-4000-8000-000000000008") },
                { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000008") },
                { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000008") },
                { "9-12y", new Guid("7e57c0de-0000-4000-8000-000000000008") },
                { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000008") }
            });

        migrationBuilder.CreateIndex(
            name: "ix_community_memberships_current",
            table: "community_memberships",
            column: "community_id",
            filter: "left_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_communities_description_trgm",
            table: "communities",
            column: "description")
            .Annotation("Npgsql:IndexMethod", "gin")
            .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

        migrationBuilder.CreateIndex(
            name: "ix_communities_name_trgm",
            table: "communities",
            column: "name")
            .Annotation("Npgsql:IndexMethod", "gin")
            .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

        // Topic names are unique ignoring case (409 name_taken). EF can't model an expression index.
        migrationBuilder.Sql(
            "CREATE UNIQUE INDEX ux_communities_topic_name ON communities (lower(name)) WHERE kind = 'Topic';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX IF EXISTS ux_communities_topic_name;");

        migrationBuilder.DropIndex(
            name: "ix_community_memberships_current",
            table: "community_memberships");

        migrationBuilder.DropIndex(
            name: "ix_communities_description_trgm",
            table: "communities");

        migrationBuilder.DropIndex(
            name: "ix_communities_name_trgm",
            table: "communities");

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000001") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000001") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000001") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000001") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000002") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000002") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000002") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000002") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000003") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000003") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000004") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000004") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "13-17y", new Guid("7e57c0de-0000-4000-8000-000000000004") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000004") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000004") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "9-12y", new Guid("7e57c0de-0000-4000-8000-000000000004") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000004") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000005") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000005") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000006") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "13-17y", new Guid("7e57c0de-0000-4000-8000-000000000006") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000006") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000006") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "9-12y", new Guid("7e57c0de-0000-4000-8000-000000000006") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000007") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000007") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "13-17y", new Guid("7e57c0de-0000-4000-8000-000000000007") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000007") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000007") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "9-12y", new Guid("7e57c0de-0000-4000-8000-000000000007") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000007") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "0-11m", new Guid("7e57c0de-0000-4000-8000-000000000008") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "12-35m", new Guid("7e57c0de-0000-4000-8000-000000000008") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "13-17y", new Guid("7e57c0de-0000-4000-8000-000000000008") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "3-5y", new Guid("7e57c0de-0000-4000-8000-000000000008") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "6-8y", new Guid("7e57c0de-0000-4000-8000-000000000008") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "9-12y", new Guid("7e57c0de-0000-4000-8000-000000000008") });

        migrationBuilder.DeleteData(
            table: "community_age_ranges",
            keyColumns: new[] { "age_range_code", "community_id" },
            keyValues: new object[] { "expecting", new Guid("7e57c0de-0000-4000-8000-000000000008") });

        migrationBuilder.DeleteData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000001"));

        migrationBuilder.DeleteData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000002"));

        migrationBuilder.DeleteData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000003"));

        migrationBuilder.DeleteData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000004"));

        migrationBuilder.DeleteData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000005"));

        migrationBuilder.DeleteData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000006"));

        migrationBuilder.DeleteData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000007"));

        migrationBuilder.DeleteData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000008"));

        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
    }
}
