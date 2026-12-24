using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261224021011_HouseRulesVersion2 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.InsertData(
            table: "house_rules",
            columns: new[] { "version", "published_at", "text" },
            values: new object[] { 2, new DateTimeOffset(new DateTime(2026, 12, 24, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "The Village house rules\n\n1. Be kind. Disagree with ideas, never with people. No bullying, shaming or name-calling.\n2. Keep children safe and private. Share a picture of a child only if they're your own or you have their parent's permission, and tick the box that says so; a moderator checks every picture before anyone else sees it. Never share a child's full name, school, address or anything else that shows who they are or where to find them, in words or in a picture (a school badge, a street sign, a house number).\n3. Keep it about parenting and family life. No selling, advertising or spam.\n4. Share experience, not diagnoses. Tips from other parents don't replace advice from a doctor, health visitor or other professional. In an emergency, call your local emergency number.\n5. Respect privacy. What people share here stays here: don't screenshot it or post it elsewhere.\n6. Report, don't retaliate. If something doesn't feel right, use Report and our moderators will look at it.\n\nBreaking these rules can mean your posts are removed or your account is suspended." });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DeleteData(
            table: "house_rules",
            keyColumn: "version",
            keyValue: 2);
    }
}
