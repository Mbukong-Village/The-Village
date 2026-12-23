using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261223231032_VideoCommentNotifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ux_notifications_video_commented_unread",
            table: "notifications",
            columns: new[] { "user_id", "video_id" },
            unique: true,
            filter: "kind = 'VideoCommented' AND read_at IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_notifications_video_commented_unread",
            table: "notifications");
    }
}
