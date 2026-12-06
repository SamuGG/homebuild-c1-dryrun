using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Workers.Migrations;

/// <inheritdoc />
public partial class _20261206113819_InitialContracts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "contracts");

        migrationBuilder.CreateTable(
            name: "contracts",
            schema: "contracts",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                document_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_contracts", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "inbox_messages",
            schema: "contracts",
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
            schema: "contracts",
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

        migrationBuilder.CreateIndex(
            name: "ix_contracts_reservation_id",
            schema: "contracts",
            table: "contracts",
            column: "reservation_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_contracts_tenant_id",
            schema: "contracts",
            table: "contracts",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_inbox_messages_processed_at",
            schema: "contracts",
            table: "inbox_messages",
            column: "processed_at");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unpublished",
            schema: "contracts",
            table: "outbox_messages",
            column: "occurred_at",
            filter: "published_at IS NULL");

        // C9 Lab 3: the worker host connects as homebuild_app, like the API (C3 Lab 7). The API's migrations create the role;
        // create it here too, so the worker's schema can be migrated on its own (its tests do).
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'homebuild_app') THEN
                    CREATE ROLE homebuild_app NOLOGIN;
                END IF;
            END $$;
            """);
        migrationBuilder.Sql("GRANT USAGE ON SCHEMA contracts TO homebuild_app;");
        migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA contracts TO homebuild_app;");
        migrationBuilder.Sql("ALTER DEFAULT PRIVILEGES IN SCHEMA contracts GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO homebuild_app;");
        // Contracts are tenant data: isolated like every tenant table. The inbox and outbox are not (the relay has no tenant).
        migrationBuilder.Sql("ALTER TABLE contracts.contracts ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("ALTER TABLE contracts.contracts FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("CREATE POLICY tenant_isolation ON contracts.contracts USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "contracts",
            schema: "contracts");

        migrationBuilder.DropTable(
            name: "inbox_messages",
            schema: "contracts");

        migrationBuilder.DropTable(
            name: "outbox_messages",
            schema: "contracts");
    }
}
