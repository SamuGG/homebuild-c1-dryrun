using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.PaymentsDb;

/// <inheritdoc />
public partial class _20261205171801_InitialPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "payments");

        migrationBuilder.CreateTable(
            name: "stage_payments_due",
            schema: "payments",
            columns: table => new
            {
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                milestone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                due_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_stage_payments_due", x => new { x.unit_id, x.milestone });
            });

        migrationBuilder.CreateIndex(
            name: "ix_stage_payments_due_tenant_id",
            schema: "payments",
            table: "stage_payments_due",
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
        migrationBuilder.Sql("GRANT USAGE ON SCHEMA payments TO homebuild_app;");
        migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA payments TO homebuild_app;");
        migrationBuilder.Sql("ALTER DEFAULT PRIVILEGES IN SCHEMA payments GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO homebuild_app;");
        migrationBuilder.Sql("ALTER TABLE payments.stage_payments_due ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("ALTER TABLE payments.stage_payments_due FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("CREATE POLICY tenant_isolation ON payments.stage_payments_due USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "stage_payments_due",
            schema: "payments");
    }
}
