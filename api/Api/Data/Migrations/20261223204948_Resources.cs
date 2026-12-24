using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261223204948_Resources : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The resources.search column is generated, so everything in it must be IMMUTABLE; array_to_string
        // is only STABLE. Topic codes are plain ASCII, so this wrapper is safe to mark IMMUTABLE.
        migrationBuilder.Sql(
            "CREATE FUNCTION resource_topics_text(topics text[]) RETURNS text LANGUAGE sql IMMUTABLE PARALLEL SAFE "
            + "AS $$ SELECT replace(array_to_string(topics, ' '), '-', ' ') $$;");

        migrationBuilder.AddColumn<string>(
            name: "country",
            table: "users",
            type: "character varying(2)",
            maxLength: 2,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "assistant_conversations",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                child_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_message_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_assistant_conversations", x => x.id);
                table.ForeignKey(
                    name: "fk_assistant_conversations_children_child_id",
                    column: x => x.child_id,
                    principalTable: "children",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_assistant_conversations_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "assistant_prompts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                text = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_assistant_prompts", x => x.id);
                table.CheckConstraint("ck_assistant_prompts_text", "char_length(btrim(text)) BETWEEN 1 AND 8000");
                table.CheckConstraint("ck_assistant_prompts_version", "version >= 1");
                table.ForeignKey(
                    name: "fk_assistant_prompts_users_created_by",
                    column: x => x.created_by,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "resources",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                source_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                source_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                age_ranges = table.Column<string[]>(type: "text[]", nullable: false),
                topics = table.Column<string[]>(type: "text[]", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                reviewer_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                reviewed_on = table.Column<DateOnly>(type: "date", nullable: true),
                reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                search = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: false, computedColumnSql: "setweight(to_tsvector('english', title), 'A') || setweight(to_tsvector('english', resource_topics_text(topics)), 'B') || setweight(to_tsvector('english', summary), 'C')", stored: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_resources", x => x.id);
                table.CheckConstraint("ck_resources_age_ranges", "cardinality(age_ranges) >= 1");
                table.CheckConstraint("ck_resources_review", "(status <> 'Reviewed' OR (reviewer_name IS NOT NULL AND char_length(btrim(reviewer_name)) >= 1 AND reviewed_on IS NOT NULL)) AND (status <> 'Draft' OR (reviewer_name IS NULL AND reviewed_on IS NULL AND reviewed_by IS NULL))");
                table.CheckConstraint("ck_resources_source_name", "char_length(btrim(source_name)) BETWEEN 1 AND 100");
                table.CheckConstraint("ck_resources_source_url", "source_url LIKE 'https://_%'");
                table.CheckConstraint("ck_resources_summary", "char_length(btrim(summary)) BETWEEN 1 AND 1000");
                table.CheckConstraint("ck_resources_title", "char_length(btrim(title)) BETWEEN 1 AND 120");
                table.CheckConstraint("ck_resources_topics", "cardinality(topics) >= 1");
                table.ForeignKey(
                    name: "fk_resources_users_created_by",
                    column: x => x.created_by,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_resources_users_reviewed_by",
                    column: x => x.reviewed_by,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "assistant_messages",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                safety_topics = table.Column<string[]>(type: "text[]", nullable: true),
                prompt_version = table.Column<int>(type: "integer", nullable: true),
                cited_resource_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'::uuid[]"),
                feedback = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                feedback_reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_assistant_messages", x => x.id);
                table.CheckConstraint("ck_assistant_messages_feedback", "(feedback IS NULL OR role = 'Assistant') AND (feedback_reason IS NULL OR feedback = 'NotHelpful')");
                table.CheckConstraint("ck_assistant_messages_outcome", "(role = 'User') = (outcome IS NULL)");
                table.CheckConstraint("ck_assistant_messages_safety_topics", "(outcome = 'SafeGuidance') = (safety_topics IS NOT NULL AND cardinality(safety_topics) >= 1)");
                table.CheckConstraint("ck_assistant_messages_text", "char_length(text) BETWEEN 1 AND 2000");
                table.ForeignKey(
                    name: "fk_assistant_messages_assistant_conversations_conversation_id",
                    column: x => x.conversation_id,
                    principalTable: "assistant_conversations",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_users_country",
            table: "users",
            sql: "country IS NULL OR country ~ '^[A-Z]{2}$'");

        migrationBuilder.CreateIndex(
            name: "ix_assistant_conversations_child_id",
            table: "assistant_conversations",
            column: "child_id");

        migrationBuilder.CreateIndex(
            name: "ix_assistant_conversations_last_message_at",
            table: "assistant_conversations",
            column: "last_message_at");

        migrationBuilder.CreateIndex(
            name: "ix_assistant_conversations_user_id_last_message_at",
            table: "assistant_conversations",
            columns: new[] { "user_id", "last_message_at" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_assistant_messages_conversation_id_created_at",
            table: "assistant_messages",
            columns: new[] { "conversation_id", "created_at" });

        migrationBuilder.CreateIndex(
            name: "ix_assistant_prompts_active",
            table: "assistant_prompts",
            column: "is_active",
            unique: true,
            filter: "is_active");

        migrationBuilder.CreateIndex(
            name: "ix_assistant_prompts_created_by",
            table: "assistant_prompts",
            column: "created_by");

        migrationBuilder.CreateIndex(
            name: "ix_assistant_prompts_version",
            table: "assistant_prompts",
            column: "version",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_resources_age_ranges",
            table: "resources",
            column: "age_ranges")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "ix_resources_created_by",
            table: "resources",
            column: "created_by");

        migrationBuilder.CreateIndex(
            name: "ix_resources_reviewed_by",
            table: "resources",
            column: "reviewed_by");

        migrationBuilder.CreateIndex(
            name: "ix_resources_search",
            table: "resources",
            column: "search",
            filter: "status = 'Reviewed'")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "ix_resources_status_updated_at",
            table: "resources",
            columns: new[] { "status", "updated_at" });

        migrationBuilder.CreateIndex(
            name: "ix_resources_title_trgm",
            table: "resources",
            column: "title",
            filter: "status = 'Reviewed'")
            .Annotation("Npgsql:IndexMethod", "gin")
            .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

        migrationBuilder.CreateIndex(
            name: "ix_resources_topics",
            table: "resources",
            column: "topics")
            .Annotation("Npgsql:IndexMethod", "gin");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "assistant_messages");

        migrationBuilder.DropTable(
            name: "assistant_prompts");

        migrationBuilder.DropTable(
            name: "resources");

        migrationBuilder.DropTable(
            name: "assistant_conversations");

        migrationBuilder.DropCheckConstraint(
            name: "ck_users_country",
            table: "users");

        migrationBuilder.DropColumn(
            name: "country",
            table: "users");

        migrationBuilder.Sql("DROP FUNCTION resource_topics_text(text[]);");
    }
}
