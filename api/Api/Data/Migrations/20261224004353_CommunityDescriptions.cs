using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261224004353_CommunityDescriptions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000001"),
            column: "description",
            value: "Naps, night waking, routines and getting some rest yourself.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000002"),
            column: "description",
            value: "Breast, bottle, first foods and fussy eaters.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000003"),
            column: "description",
            value: "Getting ready, accidents and what worked for other families.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000004"),
            column: "description",
            value: "Childcare, going back to work and balancing it all.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000005"),
            column: "description",
            value: "Getting ready for school and the first year.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000006"),
            column: "description",
            value: "Phones, tablets and TV: how much, when and what.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000007"),
            column: "description",
            value: "Everyday health questions, checkups and growing well.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000008"),
            column: "description",
            value: "Looking after yourself while you look after them.");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000001"),
            column: "description",
            value: "[PLACEHOLDER] Naps, night waking, routines and getting some rest yourself.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000002"),
            column: "description",
            value: "[PLACEHOLDER] Breast, bottle, first foods and fussy eaters.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000003"),
            column: "description",
            value: "[PLACEHOLDER] Getting ready, accidents and what worked for other families.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000004"),
            column: "description",
            value: "[PLACEHOLDER] Childcare, going back to work and balancing it all.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000005"),
            column: "description",
            value: "[PLACEHOLDER] Getting ready for school and the first year.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000006"),
            column: "description",
            value: "[PLACEHOLDER] Phones, tablets and TV: how much, when and what.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000007"),
            column: "description",
            value: "[PLACEHOLDER] Everyday health questions, checkups and growing well.");

        migrationBuilder.UpdateData(
            table: "communities",
            keyColumn: "id",
            keyValue: new Guid("7e57c0de-0000-4000-8000-000000000008"),
            column: "description",
            value: "[PLACEHOLDER] Looking after yourself while you look after them.");
    }
}
