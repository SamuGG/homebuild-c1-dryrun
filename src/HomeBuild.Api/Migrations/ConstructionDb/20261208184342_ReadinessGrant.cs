using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.ConstructionDb;

/// <inheritdoc />
public partial class _20261208184342_ReadinessGrant : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // C11 Lab 5: readiness checks, as the app role, that this schema's migrations are applied.
        migrationBuilder.Sql("GRANT SELECT ON construction.__ef_migrations_history TO homebuild_app;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("REVOKE SELECT ON construction.__ef_migrations_history FROM homebuild_app;");
    }
}
