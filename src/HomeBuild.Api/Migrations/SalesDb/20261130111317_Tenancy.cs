using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.SalesDb;

/// <inheritdoc />
public partial class _20261130111317_Tenancy : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "tenant_id",
            schema: "sales",
            table: "units",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "tenant_id",
            schema: "sales",
            table: "reservations",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.CreateIndex(
            name: "ix_units_tenant_id",
            schema: "sales",
            table: "units",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_reservations_tenant_id",
            schema: "sales",
            table: "reservations",
            column: "tenant_id");

            // C3 Lab 7: existing rows belong to the demo tenant (EF's default, the empty GUID, is readable by no tenant).
            migrationBuilder.Sql("UPDATE sales.units SET tenant_id = '0199a4f0-0000-7000-8003-000000000001';");
            migrationBuilder.Sql("UPDATE sales.reservations SET tenant_id = '0199a4f0-0000-7000-8003-000000000001';");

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
            migrationBuilder.Sql("GRANT USAGE ON SCHEMA sales TO homebuild_app;");
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA sales TO homebuild_app;");
            migrationBuilder.Sql("ALTER DEFAULT PRIVILEGES IN SCHEMA sales GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO homebuild_app;");

            // Row-level security: forced, so even the owner is subject to it unless it is a superuser.
            migrationBuilder.Sql("ALTER TABLE sales.units ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE sales.units FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY tenant_isolation ON sales.units USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
            migrationBuilder.Sql("ALTER TABLE sales.reservations ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE sales.reservations FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("CREATE POLICY tenant_isolation ON sales.reservations USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
        }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
            migrationBuilder.Sql("DROP POLICY tenant_isolation ON sales.units;");
            migrationBuilder.Sql("ALTER TABLE sales.units NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE sales.units DISABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("DROP POLICY tenant_isolation ON sales.reservations;");
            migrationBuilder.Sql("ALTER TABLE sales.reservations NO FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER TABLE sales.reservations DISABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql("ALTER DEFAULT PRIVILEGES IN SCHEMA sales REVOKE SELECT, INSERT, UPDATE, DELETE ON TABLES FROM homebuild_app;");
            migrationBuilder.Sql("REVOKE ALL ON ALL TABLES IN SCHEMA sales FROM homebuild_app;");
            migrationBuilder.Sql("REVOKE USAGE ON SCHEMA sales FROM homebuild_app;");


        migrationBuilder.DropIndex(
            name: "ix_units_tenant_id",
            schema: "sales",
            table: "units");

        migrationBuilder.DropIndex(
            name: "ix_reservations_tenant_id",
            schema: "sales",
            table: "reservations");

        migrationBuilder.DropColumn(
            name: "tenant_id",
            schema: "sales",
            table: "units");

        migrationBuilder.DropColumn(
            name: "tenant_id",
            schema: "sales",
            table: "reservations");
    }
}
