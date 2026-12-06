using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.ExtrasDb;

/// <inheritdoc />
public partial class _20261206165711_InitialExtras : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "extras");

        migrationBuilder.CreateTable(
            name: "extra_definitions",
            schema: "extras",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                development_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                unlock_milestone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                close_milestone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                conflict_group = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                max_quantity = table.Column<int>(type: "integer", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_extra_definitions", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: "extras",
            columns: table => new
            {
                message_id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_inbox_messages", x => x.message_id);
            });

        migrationBuilder.CreateTable(
            name: "outbox_messages",
            schema: "extras",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempts = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_outbox_messages", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "unit_progress",
            schema: "extras",
            columns: table => new
            {
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                development_id = table.Column<Guid>(type: "uuid", nullable: true),
                latest_milestone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_unit_progress", x => x.unit_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_extra_definitions_development_id",
            schema: "extras",
            table: "extra_definitions",
            column: "development_id");

        migrationBuilder.CreateIndex(
            name: "ix_extra_definitions_tenant_id",
            schema: "extras",
            table: "extra_definitions",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_inbox_messages_processed_at",
            schema: "extras",
            table: "inbox_messages",
            column: "processed_at");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unpublished",
            schema: "extras",
            table: "outbox_messages",
            column: "occurred_at",
            filter: "published_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_unit_progress_tenant_id",
            schema: "extras",
            table: "unit_progress",
            column: "tenant_id");

        // Row-level security on Extras' tenant data; the inbox and outbox are not tenant data (the relay reads every tenant).
        migrationBuilder.Sql("GRANT USAGE ON SCHEMA extras TO homebuild_app;");
        migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA extras TO homebuild_app;");
        migrationBuilder.Sql("ALTER DEFAULT PRIVILEGES IN SCHEMA extras GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO homebuild_app;");
        foreach (var table in new[] { "extra_definitions", "unit_progress" })
        {
            migrationBuilder.Sql($"ALTER TABLE extras.{table} ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql($"ALTER TABLE extras.{table} FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql($"CREATE POLICY tenant_isolation ON extras.{table} USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
        }

        // The demo development's extras (demo tenant). Two kitchen upgrades conflict; parking allows two spaces.
        migrationBuilder.Sql("""
            INSERT INTO extras.extra_definitions (id, tenant_id, development_id, name, category, price, currency, unlock_milestone, close_milestone, conflict_group, max_quantity) VALUES
              ('0199a4f0-0000-7000-800a-000000000001', '0199a4f0-0000-7000-8003-000000000001', '0199a4f0-0000-7000-8000-000000000001', 'Kitchen upgrade: premium', 'kitchen', 4500.00, 'GBP', 'Frame', 'FirstFix', 'kitchen', 1),
              ('0199a4f0-0000-7000-800a-000000000002', '0199a4f0-0000-7000-8003-000000000001', '0199a4f0-0000-7000-8000-000000000001', 'Kitchen upgrade: designer', 'kitchen', 8200.00, 'GBP', 'Frame', 'FirstFix', 'kitchen', 1),
              ('0199a4f0-0000-7000-800a-000000000003', '0199a4f0-0000-7000-8003-000000000001', '0199a4f0-0000-7000-8000-000000000001', 'Oak flooring', 'flooring', 3100.00, 'GBP', 'Frame', 'Plastering', NULL, 1),
              ('0199a4f0-0000-7000-800a-000000000004', '0199a4f0-0000-7000-8003-000000000001', '0199a4f0-0000-7000-8000-000000000001', 'Smart home pack', 'smart-home', 1800.00, 'GBP', 'Roof', 'SecondFix', NULL, 1),
              ('0199a4f0-0000-7000-800a-000000000005', '0199a4f0-0000-7000-8003-000000000001', '0199a4f0-0000-7000-8000-000000000001', 'Solar panels', 'solar', 6400.00, 'GBP', 'Roof', 'UtilitiesConnected', NULL, 1),
              ('0199a4f0-0000-7000-800a-000000000006', '0199a4f0-0000-7000-8003-000000000001', '0199a4f0-0000-7000-8000-000000000001', 'Landscaped garden', 'landscaping', 2500.00, 'GBP', 'FirstFix', 'PracticalCompletion', NULL, 1),
              ('0199a4f0-0000-7000-800a-000000000007', '0199a4f0-0000-7000-8003-000000000001', '0199a4f0-0000-7000-8000-000000000001', 'Parking space', 'parking', 9000.00, 'GBP', 'Foundations', 'PracticalCompletion', NULL, 2);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "extra_definitions",
            schema: "extras");

        migrationBuilder.DropTable(
            name: "inbox_messages",
            schema: "extras");

        migrationBuilder.DropTable(
            name: "outbox_messages",
            schema: "extras");

        migrationBuilder.DropTable(
            name: "unit_progress",
            schema: "extras");
    }
}
