using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261130111314_Tenancy : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "tenant_id",
            schema: "catalogue",
            table: "units",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "tenant_id",
            schema: "catalogue",
            table: "unit_prices",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "tenant_id",
            schema: "catalogue",
            table: "developments",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.CreateIndex(
            name: "ix_units_tenant_id",
            schema: "catalogue",
            table: "units",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_unit_prices_tenant_id",
            schema: "catalogue",
            table: "unit_prices",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_developments_tenant_id",
            schema: "catalogue",
            table: "developments",
            column: "tenant_id");

            // C3 Lab 7: existing rows belong to the demo tenant (EF's default, the empty GUID, is readable by no tenant).
            migrationBuilder.Sql("UPDATE catalogue.developments SET tenant_id = '0199a4f0-0000-7000-8003-000000000001';");
            migrationBuilder.Sql("UPDATE catalogue.units SET tenant_id = '0199a4f0-0000-7000-8003-000000000001';");
            migrationBuilder.Sql("UPDATE catalogue.unit_prices SET tenant_id = '0199a4f0-0000-7000-8003-000000000001';");

            // The app role: no login here (each environment grants LOGIN and a password outside the repository), not the owner, so policies apply.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'homebuild_app') THEN
                        CREATE ROLE homebuild_app NOLOGIN;
                    END IF;
                EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL; -- another database created it concurrently
                END $$;
                """);
            migrationBuilder.Sql("GRANT USAGE ON SCHEMA catalogue TO homebuild_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA catalogue TO homebuild_app;");
            migrationBuilder.Sql("ALTER DEFAULT PRIVILEGES IN SCHEMA catalogue GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO homebuild_app;");

            // Row-level security: forced, so even the owner is subject to it unless it is a superuser.
            migrationBuilder.Sql("ALTER TABLE catalogue.developments ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE catalogue.developments FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY tenant_isolation ON catalogue.developments USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
            migrationBuilder.Sql("ALTER TABLE catalogue.units ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE catalogue.units FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY tenant_isolation ON catalogue.units USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
            migrationBuilder.Sql("ALTER TABLE catalogue.unit_prices ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE catalogue.unit_prices FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY tenant_isolation ON catalogue.unit_prices USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
        }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
            migrationBuilder.Sql("DROP POLICY tenant_isolation ON catalogue.developments;");
            migrationBuilder.Sql("ALTER TABLE catalogue.developments NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE catalogue.developments DISABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("DROP POLICY tenant_isolation ON catalogue.units;");
            migrationBuilder.Sql("ALTER TABLE catalogue.units NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE catalogue.units DISABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("DROP POLICY tenant_isolation ON catalogue.unit_prices;");
            migrationBuilder.Sql("ALTER TABLE catalogue.unit_prices NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE catalogue.unit_prices DISABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER DEFAULT PRIVILEGES IN SCHEMA catalogue REVOKE SELECT, INSERT, UPDATE, DELETE ON TABLES FROM homebuild_app;");
            migrationBuilder.Sql("REVOKE ALL ON ALL TABLES IN SCHEMA catalogue FROM homebuild_app;");
            migrationBuilder.Sql("REVOKE USAGE ON SCHEMA catalogue FROM homebuild_app;");


        migrationBuilder.DropIndex(
            name: "ix_units_tenant_id",
            schema: "catalogue",
            table: "units");

        migrationBuilder.DropIndex(
            name: "ix_unit_prices_tenant_id",
            schema: "catalogue",
            table: "unit_prices");

        migrationBuilder.DropIndex(
            name: "ix_developments_tenant_id",
            schema: "catalogue",
            table: "developments");

        migrationBuilder.DropColumn(
            name: "tenant_id",
            schema: "catalogue",
            table: "units");

        migrationBuilder.DropColumn(
            name: "tenant_id",
            schema: "catalogue",
            table: "unit_prices");

        migrationBuilder.DropColumn(
            name: "tenant_id",
            schema: "catalogue",
            table: "developments");
    }
}
