using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261223202418_KidsZone : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "kids_child_settings",
            columns: table => new
            {
                child_id = table.Column<Guid>(type: "uuid", nullable: false),
                play_next = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                daily_minutes = table.Column<int>(type: "integer", nullable: true),
                time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                extra_minutes_today = table.Column<int>(type: "integer", nullable: false),
                extra_minutes_date = table.Column<DateOnly>(type: "date", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_kids_child_settings", x => x.child_id);
                table.CheckConstraint("ck_kids_child_settings_daily_minutes", "daily_minutes IS NULL OR daily_minutes BETWEEN 15 AND 240");
                table.CheckConstraint("ck_kids_child_settings_extra_minutes", "extra_minutes_today >= 0 AND (extra_minutes_today = 0 OR extra_minutes_date IS NOT NULL)");
                table.CheckConstraint("ck_kids_child_settings_time_zone", "char_length(time_zone) >= 1");
                table.ForeignKey(
                    name: "fk_kids_child_settings_children_child_id",
                    column: x => x.child_id,
                    principalTable: "children",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "kids_watch_history",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                child_id = table.Column<Guid>(type: "uuid", nullable: false),
                video_id = table.Column<Guid>(type: "uuid", nullable: true),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                seconds = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_kids_watch_history", x => x.id);
                table.CheckConstraint("ck_kids_watch_history_seconds", "seconds >= 0");
                table.ForeignKey(
                    name: "fk_kids_watch_history_children_child_id",
                    column: x => x.child_id,
                    principalTable: "children",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_kids_watch_history_videos_video_id",
                    column: x => x.video_id,
                    principalTable: "videos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "kids_zone_pins",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                pin_hash = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                failed_attempts = table.Column<int>(type: "integer", nullable: false),
                locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_kids_zone_pins", x => x.user_id);
                table.CheckConstraint("ck_kids_zone_pins_failed_attempts", "failed_attempts >= 0");
                table.CheckConstraint("ck_kids_zone_pins_hash", "char_length(pin_hash) >= 1");
                table.ForeignKey(
                    name: "fk_kids_zone_pins_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_kids_watch_history_child_id_started_at",
            table: "kids_watch_history",
            columns: new[] { "child_id", "started_at" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_kids_watch_history_video_id",
            table: "kids_watch_history",
            column: "video_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "kids_child_settings");

        migrationBuilder.DropTable(
            name: "kids_watch_history");

        migrationBuilder.DropTable(
            name: "kids_zone_pins");
    }
}
