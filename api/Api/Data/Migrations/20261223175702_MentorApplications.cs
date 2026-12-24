using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261223175702_MentorApplications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "mentor_application_id",
            table: "notifications",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "codes_of_conduct",
            columns: table => new
            {
                version = table.Column<int>(type: "integer", nullable: false),
                text = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_codes_of_conduct", x => x.version);
            });

        migrationBuilder.CreateTable(
            name: "mentor_applications",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                statement = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                code_of_conduct_version = table.Column<int>(type: "integer", nullable: false),
                code_of_conduct_accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                references_deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_mentor_applications", x => x.id);
                table.CheckConstraint("ck_mentor_applications_decided", "status NOT IN ('Approved', 'Rejected', 'Suspended') OR decided_at IS NOT NULL");
                table.CheckConstraint("ck_mentor_applications_statement", "char_length(btrim(statement)) >= 1");
                table.ForeignKey(
                    name: "fk_mentor_applications_codes_of_conduct_code_of_conduct_version",
                    column: x => x.code_of_conduct_version,
                    principalTable: "codes_of_conduct",
                    principalColumn: "version",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_mentor_applications_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "mentor_application_events",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                application_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                to_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                changed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_mentor_application_events", x => x.id);
                table.CheckConstraint("ck_mentor_application_events_note", "to_status NOT IN ('Rejected', 'Suspended') OR (note IS NOT NULL AND char_length(btrim(note)) >= 1)");
                table.ForeignKey(
                    name: "fk_mentor_application_events_mentor_applications_application_id",
                    column: x => x.application_id,
                    principalTable: "mentor_applications",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_mentor_application_events_users_changed_by_id",
                    column: x => x.changed_by_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "mentor_application_references",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                application_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                relationship = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_mentor_application_references", x => x.id);
                table.CheckConstraint("ck_mentor_references_contact", "email IS NOT NULL OR phone IS NOT NULL");
                table.CheckConstraint("ck_mentor_references_name", "char_length(btrim(name)) >= 1");
                table.ForeignKey(
                    name: "fk_mentor_application_references_mentor_applications_applicati",
                    column: x => x.application_id,
                    principalTable: "mentor_applications",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "codes_of_conduct",
            columns: new[] { "version", "published_at", "text" },
            values: new object[] { 1, new DateTimeOffset(new DateTime(2026, 12, 23, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "[PLACEHOLDER] Mentor code of conduct: listen first, stay within your experience, keep what parents share private, and never meet a child alone." });

        migrationBuilder.CreateIndex(
            name: "ix_notifications_mentor_application_id",
            table: "notifications",
            column: "mentor_application_id");

        migrationBuilder.CreateIndex(
            name: "ix_mentor_application_events_changed_by_id",
            table: "mentor_application_events",
            column: "changed_by_id");

        migrationBuilder.CreateIndex(
            name: "ix_mentor_application_events_history",
            table: "mentor_application_events",
            columns: new[] { "application_id", "created_at" });

        migrationBuilder.CreateIndex(
            name: "ix_mentor_references_application",
            table: "mentor_application_references",
            column: "application_id");

        migrationBuilder.CreateIndex(
            name: "ix_mentor_applications_code_of_conduct_version",
            table: "mentor_applications",
            column: "code_of_conduct_version");

        migrationBuilder.CreateIndex(
            name: "ix_mentor_applications_open",
            table: "mentor_applications",
            column: "user_id",
            unique: true,
            filter: "status IN ('Submitted', 'InReview', 'Approved', 'Suspended')");

        migrationBuilder.CreateIndex(
            name: "ix_mentor_applications_queue",
            table: "mentor_applications",
            columns: new[] { "status", "submitted_at", "id" });

        migrationBuilder.AddForeignKey(
            name: "fk_notifications_mentor_applications_mentor_application_id",
            table: "notifications",
            column: "mentor_application_id",
            principalTable: "mentor_applications",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_notifications_mentor_applications_mentor_application_id",
            table: "notifications");

        migrationBuilder.DropTable(
            name: "mentor_application_events");

        migrationBuilder.DropTable(
            name: "mentor_application_references");

        migrationBuilder.DropTable(
            name: "mentor_applications");

        migrationBuilder.DropTable(
            name: "codes_of_conduct");

        migrationBuilder.DropIndex(
            name: "ix_notifications_mentor_application_id",
            table: "notifications");

        migrationBuilder.DropColumn(
            name: "mentor_application_id",
            table: "notifications");
    }
}
