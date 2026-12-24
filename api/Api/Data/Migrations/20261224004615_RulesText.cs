using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261224004615_RulesText : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            table: "codes_of_conduct",
            keyColumn: "version",
            keyValue: 1,
            column: "text",
            value: "The Village Mentor code of conduct\n\n1. Listen first. Help parents find their own way rather than telling them what they must do.\n2. Stay within your experience. Share what you've lived and learned, and point parents to a doctor, health visitor or other professional for medical, legal or mental health questions.\n3. Keep what parents share private. Never repeat it or post it elsewhere.\n4. Keep contact in The Village. Don't move conversations to personal phone numbers, email or social media, and never ask for or accept money or gifts.\n5. Never meet or contact a child alone, online or in person.\n6. Raise concerns at once. If you think a child or parent may be at risk of harm, report it through The Village straight away, and call emergency services if someone is in immediate danger.\n7. Treat every family fairly and with respect, whatever their background, beliefs or way of parenting.\n\nBreaking this code can mean losing your Mentor role.");

        migrationBuilder.UpdateData(
            table: "house_rules",
            keyColumn: "version",
            keyValue: 1,
            column: "text",
            value: "The Village house rules\n\n1. Be kind. Disagree with ideas, never with people. No bullying, shaming or name-calling.\n2. Keep children safe and private. Don't share a child's full name, school, address, photos or anything else that could identify them, whether they're yours or someone else's.\n3. Keep it about parenting and family life. No selling, advertising or spam.\n4. Share experience, not diagnoses. Tips from other parents don't replace advice from a doctor, health visitor or other professional. In an emergency, call your local emergency number.\n5. Respect privacy. What people share here stays here: don't screenshot it or post it elsewhere.\n6. Report, don't retaliate. If something doesn't feel right, use Report and our moderators will look at it.\n\nBreaking these rules can mean your posts are removed or your account is suspended.");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            table: "codes_of_conduct",
            keyColumn: "version",
            keyValue: 1,
            column: "text",
            value: "[PLACEHOLDER] Mentor code of conduct: listen first, stay within your experience, keep what parents share private, and never meet a child alone.");

        migrationBuilder.UpdateData(
            table: "house_rules",
            keyColumn: "version",
            keyValue: 1,
            column: "text",
            value: "[PLACEHOLDER] House rules: be kind, keep it about parenting, and never share a child's personal details.");
    }
}
