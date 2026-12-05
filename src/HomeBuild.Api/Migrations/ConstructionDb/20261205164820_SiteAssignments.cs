using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.ConstructionDb;

/// <inheritdoc />
public partial class _20261205164820_SiteAssignments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "site_assignments",
            schema: "construction",
            columns: table => new
            {
                site_manager = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                development_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_site_assignments", x => new { x.site_manager, x.development_id });
            });

        migrationBuilder.CreateIndex(
            name: "ix_site_assignments_tenant_id",
            schema: "construction",
            table: "site_assignments",
            column: "tenant_id");

        // C7 Lab 4: same tenant isolation as build_progress (default privileges already grant homebuild_app).
        migrationBuilder.Sql("ALTER TABLE construction.site_assignments ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("ALTER TABLE construction.site_assignments FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("CREATE POLICY tenant_isolation ON construction.site_assignments USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");

        // Demo site managers: A runs Riverside Gardens, B runs Orchard Fields (both in the demo tenant).
        migrationBuilder.Sql("""
            INSERT INTO construction.site_assignments (site_manager, development_id, tenant_id) VALUES
              ('0199a4f0-0000-7000-8007-0000000000a1', '0199a4f0-0000-7000-8000-000000000001', '0199a4f0-0000-7000-8003-000000000001'),
              ('0199a4f0-0000-7000-8007-0000000000b1', '0199a4f0-0000-7000-8000-000000000002', '0199a4f0-0000-7000-8003-000000000001');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "site_assignments",
            schema: "construction");
    }
}
