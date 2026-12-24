using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261206235925_RolesAndRoleRequests : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "created_at",
            table: "profiles",
            type: "timestamp with time zone",
            nullable: false,
            defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

        migrationBuilder.CreateTable(
            name: "role_requests",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                role_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_role_requests", x => x.id);
                table.ForeignKey(
                    name: "fk_role_requests_roles_role_id",
                    column: x => x.role_id,
                    principalTable: "roles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_role_requests_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "roles",
            columns: new[] { "id", "concurrency_stamp", "description", "name", "normalized_name" },
            values: new object[,]
            {
                { new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000001"), "0b6f1a7e-1c1e-4d2a-9a01-000000000001", "Parent; can manage child profiles", "Parent", "PARENT" },
                { new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000002"), "0b6f1a7e-1c1e-4d2a-9a01-000000000002", "Community volunteer; needs Admin approval", "Mentor", "MENTOR" },
                { new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000003"), "0b6f1a7e-1c1e-4d2a-9a01-000000000003", "Works with children under 10; needs Admin approval", "Specialist", "SPECIALIST" },
                { new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000004"), "0b6f1a7e-1c1e-4d2a-9a01-000000000004", "Can view and suspend users", "Moderator", "MODERATOR" },
                { new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000005"), "0b6f1a7e-1c1e-4d2a-9a01-000000000005", "Full access, including approving roles", "Admin", "ADMIN" }
            });

        migrationBuilder.CreateIndex(
            name: "ix_role_requests_role_id",
            table: "role_requests",
            column: "role_id");

        migrationBuilder.CreateIndex(
            name: "ix_role_requests_status",
            table: "role_requests",
            column: "status");

        migrationBuilder.CreateIndex(
            name: "ix_role_requests_user_id",
            table: "role_requests",
            column: "user_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "role_requests");

        migrationBuilder.DeleteData(
            table: "roles",
            keyColumn: "id",
            keyValue: new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000001"));

        migrationBuilder.DeleteData(
            table: "roles",
            keyColumn: "id",
            keyValue: new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000002"));

        migrationBuilder.DeleteData(
            table: "roles",
            keyColumn: "id",
            keyValue: new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000003"));

        migrationBuilder.DeleteData(
            table: "roles",
            keyColumn: "id",
            keyValue: new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000004"));

        migrationBuilder.DeleteData(
            table: "roles",
            keyColumn: "id",
            keyValue: new Guid("0b6f1a7e-1c1e-4d2a-9a01-000000000005"));

        migrationBuilder.DropColumn(
            name: "created_at",
            table: "profiles");
    }
}
