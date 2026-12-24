using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261223172611_Sessions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "email",
            table: "notifications",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "emailed_at",
            table: "notifications",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "session_id",
            table: "notifications",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "sessions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                community_id = table.Column<Guid>(type: "uuid", nullable: false),
                host_id = table.Column<Guid>(type: "uuid", nullable: false),
                title = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                flagged_by_screening = table.Column<bool>(type: "boolean", nullable: false),
                starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                duration_minutes = table.Column<int>(type: "integer", nullable: false),
                capacity = table.Column<int>(type: "integer", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                acs_room_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                locked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cancelled_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sessions", x => x.id);
                table.CheckConstraint("ck_sessions_cancelled", "(status = 'Cancelled') = (cancelled_at IS NOT NULL)");
                table.CheckConstraint("ck_sessions_capacity", "capacity BETWEEN 2 AND 100");
                table.CheckConstraint("ck_sessions_duration", "duration_minutes BETWEEN 15 AND 180");
                table.CheckConstraint("ck_sessions_title", "char_length(btrim(title)) >= 1");
                table.ForeignKey(
                    name: "fk_sessions_communities_community_id",
                    column: x => x.community_id,
                    principalTable: "communities",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_sessions_users_cancelled_by_id",
                    column: x => x.cancelled_by_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_sessions_users_host_id",
                    column: x => x.host_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "session_chat_messages",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                author_id = table.Column<Guid>(type: "uuid", nullable: false),
                text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                flagged_by_screening = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                deleted_by_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_session_chat_messages", x => x.id);
                table.CheckConstraint("ck_session_chat_messages_text", "char_length(btrim(text)) >= 1");
                table.ForeignKey(
                    name: "fk_session_chat_messages_sessions_session_id",
                    column: x => x.session_id,
                    principalTable: "sessions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_session_chat_messages_users_author_id",
                    column: x => x.author_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_session_chat_messages_users_deleted_by_id",
                    column: x => x.deleted_by_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "session_registrations",
            columns: table => new
            {
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                registered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                muted = table.Column<bool>(type: "boolean", nullable: false),
                acs_user_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_session_registrations", x => new { x.session_id, x.user_id });
                table.CheckConstraint("ck_session_registrations_registered_at", "status <> 'Registered' OR registered_at IS NOT NULL");
                table.ForeignKey(
                    name: "fk_session_registrations_sessions_session_id",
                    column: x => x.session_id,
                    principalTable: "sessions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_session_registrations_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "session_reminders_sent",
            columns: table => new
            {
                session_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_session_reminders_sent", x => new { x.session_id, x.user_id, x.kind, x.starts_at });
                table.ForeignKey(
                    name: "fk_session_reminders_sent_sessions_session_id",
                    column: x => x.session_id,
                    principalTable: "sessions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_session_reminders_sent_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_notifications_session_id",
            table: "notifications",
            column: "session_id");

        migrationBuilder.CreateIndex(
            name: "ix_notifications_to_email",
            table: "notifications",
            column: "created_at",
            filter: "email AND emailed_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_session_chat_messages_author_id",
            table: "session_chat_messages",
            column: "author_id");

        migrationBuilder.CreateIndex(
            name: "ix_session_chat_messages_deleted_by_id",
            table: "session_chat_messages",
            column: "deleted_by_id");

        migrationBuilder.CreateIndex(
            name: "ix_session_chat_messages_session",
            table: "session_chat_messages",
            columns: new[] { "session_id", "created_at" });

        migrationBuilder.CreateIndex(
            name: "ix_session_registrations_queue",
            table: "session_registrations",
            columns: new[] { "session_id", "status", "requested_at" });

        migrationBuilder.CreateIndex(
            name: "ix_session_registrations_user",
            table: "session_registrations",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_session_reminders_sent_user_id",
            table: "session_reminders_sent",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_sessions_cancelled_by_id",
            table: "sessions",
            column: "cancelled_by_id");

        migrationBuilder.CreateIndex(
            name: "ix_sessions_community_upcoming",
            table: "sessions",
            columns: new[] { "community_id", "starts_at" },
            filter: "status = 'Scheduled'");

        migrationBuilder.CreateIndex(
            name: "ix_sessions_host",
            table: "sessions",
            column: "host_id");

        migrationBuilder.CreateIndex(
            name: "ix_sessions_room",
            table: "sessions",
            column: "acs_room_id",
            unique: true,
            filter: "acs_room_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_sessions_scheduled_start",
            table: "sessions",
            column: "starts_at",
            filter: "status = 'Scheduled'");

        migrationBuilder.AddForeignKey(
            name: "fk_notifications_live_sessions_session_id",
            table: "notifications",
            column: "session_id",
            principalTable: "sessions",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_notifications_live_sessions_session_id",
            table: "notifications");

        migrationBuilder.DropTable(
            name: "session_chat_messages");

        migrationBuilder.DropTable(
            name: "session_registrations");

        migrationBuilder.DropTable(
            name: "session_reminders_sent");

        migrationBuilder.DropTable(
            name: "sessions");

        migrationBuilder.DropIndex(
            name: "ix_notifications_session_id",
            table: "notifications");

        migrationBuilder.DropIndex(
            name: "ix_notifications_to_email",
            table: "notifications");

        migrationBuilder.DropColumn(
            name: "email",
            table: "notifications");

        migrationBuilder.DropColumn(
            name: "emailed_at",
            table: "notifications");

        migrationBuilder.DropColumn(
            name: "session_id",
            table: "notifications");
    }
}
