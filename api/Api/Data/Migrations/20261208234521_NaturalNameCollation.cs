using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261208234521_NaturalNameCollation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:CollationDefinition:natural_sort", "und-u-kn-true,und-u-kn-true,icu,True")
            .Annotation("Npgsql:CollationSchemasResolved", true)
            .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
            .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
            .OldAnnotation("Npgsql:CollationDefinition:natural_sort", "und-u-kn-true,und-u-kn-true,icu,True")
            .OldAnnotation("Npgsql:CollationSchemasResolved", true)
            .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
    }
}
