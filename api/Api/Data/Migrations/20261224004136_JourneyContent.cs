using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261224004136_JourneyContent : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 12);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 13);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 22);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 23);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 32);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 33);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 42);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 43);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 52);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 53);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 62);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 63);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 72);

        migrationBuilder.DeleteData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 73);

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 11,
            columns: new[] { "description", "title" },
            values: new object[] { "Many families make a simple birth plan, pack a hospital bag, and sort out a car seat and a safe place for the baby to sleep. Ask your midwife or doctor about anything you're unsure of.", "Getting ready for birth" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 21,
            columns: new[] { "description", "title" },
            values: new object[] { "Many babies roll over by around 6 months, sit without support by around 9 months, and babble sounds like \"ba\" and \"da\". Every child develops at their own pace. If you're worried, talk to your health visitor or doctor.", "Rolling, sitting and first sounds" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 31,
            columns: new[] { "description", "title" },
            values: new object[] { "Most children walk by around 18 months and say a few words, then begin putting two words together, like \"more milk\", by around 2 years. Every child develops at their own pace. If you're worried, talk to your health visitor or doctor.", "Walking and first words" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 41,
            columns: new[] { "description", "title" },
            values: new object[] { "Many children this age take turns in games, speak in full sentences, and can dress themselves with a little help. Every child develops at their own pace. If you're worried, talk to your health visitor or doctor.", "Playing and talking with others" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 51,
            columns: new[] { "description", "title" },
            values: new object[] { "Many children start reading on their own and form closer friendships. Reading together and asking about their day help them build confidence.", "Reading and growing friendships" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 61,
            columns: new[] { "description", "title" },
            values: new object[] { "Puberty often starts between about 8 and 13 for girls and 9 and 14 for boys. Talking early and simply about body changes helps children feel prepared rather than worried.", "Getting ready for puberty" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 71,
            columns: new[] { "description", "title" },
            values: new object[] { "Teens take on more responsibility, from schoolwork to their own choices online and with friends. Agree boundaries together, keep talking, and look out for changes in mood or sleep that last.", "Growing independence" });

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 1,
            column: "summary",
            value: "Your baby is on the way. Rest when you can, go to your antenatal checkups, and get ready together at a pace that suits your family.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 2,
            column: "summary",
            value: "The first year brings huge change: feeding, sleeping and getting to know each other. Lean on your village and your health visitor along the way.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 3,
            column: "summary",
            value: "Toddlers are on the move, learning words and testing limits. Simple routines, plenty of talking and patience with big feelings help them feel safe.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 4,
            column: "summary",
            value: "Preschoolers are curious, chatty and learning to play with others. Play, stories and steady routines help them get ready for school.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 5,
            column: "summary",
            value: "School becomes a big part of life. Children are reading, making friends and wanting more independence, while still needing you close.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 6,
            column: "summary",
            value: "Children grow more independent and friendships matter more. The first signs of puberty may appear, so keep conversations open and honest.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 7,
            column: "summary",
            value: "Teenagers are working out who they are. They need more privacy and independence, and still need to know you're there for them.");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 11,
            columns: new[] { "description", "title" },
            values: new object[] { "[PLACEHOLDER] Short description of milestone 1 for the Expecting stage.", "[PLACEHOLDER] Expecting milestone 1" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 21,
            columns: new[] { "description", "title" },
            values: new object[] { "[PLACEHOLDER] Short description of milestone 1 for the 0–11 months stage.", "[PLACEHOLDER] 0–11 months milestone 1" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 31,
            columns: new[] { "description", "title" },
            values: new object[] { "[PLACEHOLDER] Short description of milestone 1 for the 12–35 months stage.", "[PLACEHOLDER] 12–35 months milestone 1" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 41,
            columns: new[] { "description", "title" },
            values: new object[] { "[PLACEHOLDER] Short description of milestone 1 for the 3–5 years stage.", "[PLACEHOLDER] 3–5 years milestone 1" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 51,
            columns: new[] { "description", "title" },
            values: new object[] { "[PLACEHOLDER] Short description of milestone 1 for the 6–8 years stage.", "[PLACEHOLDER] 6–8 years milestone 1" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 61,
            columns: new[] { "description", "title" },
            values: new object[] { "[PLACEHOLDER] Short description of milestone 1 for the 9–12 years stage.", "[PLACEHOLDER] 9–12 years milestone 1" });

        migrationBuilder.UpdateData(
            table: "journey_milestones",
            keyColumn: "id",
            keyValue: 71,
            columns: new[] { "description", "title" },
            values: new object[] { "[PLACEHOLDER] Short description of milestone 1 for the 13–17 years stage.", "[PLACEHOLDER] 13–17 years milestone 1" });

        migrationBuilder.InsertData(
            table: "journey_milestones",
            columns: new[] { "id", "description", "stage_id", "title" },
            values: new object[,]
            {
                { 12, "[PLACEHOLDER] Short description of milestone 2 for the Expecting stage.", 1, "[PLACEHOLDER] Expecting milestone 2" },
                { 13, "[PLACEHOLDER] Short description of milestone 3 for the Expecting stage.", 1, "[PLACEHOLDER] Expecting milestone 3" },
                { 22, "[PLACEHOLDER] Short description of milestone 2 for the 0–11 months stage.", 2, "[PLACEHOLDER] 0–11 months milestone 2" },
                { 23, "[PLACEHOLDER] Short description of milestone 3 for the 0–11 months stage.", 2, "[PLACEHOLDER] 0–11 months milestone 3" },
                { 32, "[PLACEHOLDER] Short description of milestone 2 for the 12–35 months stage.", 3, "[PLACEHOLDER] 12–35 months milestone 2" },
                { 33, "[PLACEHOLDER] Short description of milestone 3 for the 12–35 months stage.", 3, "[PLACEHOLDER] 12–35 months milestone 3" },
                { 42, "[PLACEHOLDER] Short description of milestone 2 for the 3–5 years stage.", 4, "[PLACEHOLDER] 3–5 years milestone 2" },
                { 43, "[PLACEHOLDER] Short description of milestone 3 for the 3–5 years stage.", 4, "[PLACEHOLDER] 3–5 years milestone 3" },
                { 52, "[PLACEHOLDER] Short description of milestone 2 for the 6–8 years stage.", 5, "[PLACEHOLDER] 6–8 years milestone 2" },
                { 53, "[PLACEHOLDER] Short description of milestone 3 for the 6–8 years stage.", 5, "[PLACEHOLDER] 6–8 years milestone 3" },
                { 62, "[PLACEHOLDER] Short description of milestone 2 for the 9–12 years stage.", 6, "[PLACEHOLDER] 9–12 years milestone 2" },
                { 63, "[PLACEHOLDER] Short description of milestone 3 for the 9–12 years stage.", 6, "[PLACEHOLDER] 9–12 years milestone 3" },
                { 72, "[PLACEHOLDER] Short description of milestone 2 for the 13–17 years stage.", 7, "[PLACEHOLDER] 13–17 years milestone 2" },
                { 73, "[PLACEHOLDER] Short description of milestone 3 for the 13–17 years stage.", 7, "[PLACEHOLDER] 13–17 years milestone 3" }
            });

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 1,
            column: "summary",
            value: "[PLACEHOLDER] Summary of the Expecting stage.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 2,
            column: "summary",
            value: "[PLACEHOLDER] Summary of the 0–11 months stage.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 3,
            column: "summary",
            value: "[PLACEHOLDER] Summary of the 12–35 months stage.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 4,
            column: "summary",
            value: "[PLACEHOLDER] Summary of the 3–5 years stage.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 5,
            column: "summary",
            value: "[PLACEHOLDER] Summary of the 6–8 years stage.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 6,
            column: "summary",
            value: "[PLACEHOLDER] Summary of the 9–12 years stage.");

        migrationBuilder.UpdateData(
            table: "journey_stages",
            keyColumn: "id",
            keyValue: 7,
            column: "summary",
            value: "[PLACEHOLDER] Summary of the 13–17 years stage.");
    }
}
