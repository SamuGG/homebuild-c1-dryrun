using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.ConstructionDb;

/// <inheritdoc />
public partial class _20261205124724_InitialConstruction : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "construction");

        migrationBuilder.CreateTable(
            name: "build_progress",
            schema: "construction",
            columns: table => new
            {
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                development_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                milestones = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_build_progress", x => x.unit_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_build_progress_development_id",
            schema: "construction",
            table: "build_progress",
            column: "development_id");

        migrationBuilder.CreateIndex(
            name: "ix_build_progress_tenant_id",
            schema: "construction",
            table: "build_progress",
            column: "tenant_id");

        // C3 Lab 7's rules for every tenant table: the app role may use it, and row-level security limits rows to the tenant.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'homebuild_app') THEN
                    CREATE ROLE homebuild_app NOLOGIN;
                END IF;
            EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
            END $$;
            """);
        migrationBuilder.Sql("GRANT USAGE ON SCHEMA construction TO homebuild_app;");
        migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA construction TO homebuild_app;");
        migrationBuilder.Sql("ALTER DEFAULT PRIVILEGES IN SCHEMA construction GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO homebuild_app;");
        migrationBuilder.Sql("ALTER TABLE construction.build_progress ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("ALTER TABLE construction.build_progress FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("CREATE POLICY tenant_isolation ON construction.build_progress USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "build_progress",
            schema: "construction");
    }
}
