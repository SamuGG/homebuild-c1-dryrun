using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.PaymentsDb;

/// <inheritdoc />
public partial class _20261205192040_DepositsAndWebhookEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "deposits",
            schema: "payments",
            columns: table => new
            {
                session_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount_minor = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_deposits", x => x.session_id);
            });

        migrationBuilder.CreateTable(
            name: "processed_webhook_events",
            schema: "payments",
            columns: table => new
            {
                event_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_processed_webhook_events", x => x.event_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_deposits_reservation_id",
            schema: "payments",
            table: "deposits",
            column: "reservation_id");

        migrationBuilder.CreateIndex(
            name: "ix_deposits_tenant_id",
            schema: "payments",
            table: "deposits",
            column: "tenant_id");

        // C8 Lab 2: deposits are tenant data, like stage payments (C7). Event IDs are not: a foreign event has no tenant.
        migrationBuilder.Sql("ALTER TABLE payments.deposits ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("ALTER TABLE payments.deposits FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("CREATE POLICY tenant_isolation ON payments.deposits USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "deposits",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "processed_webhook_events",
            schema: "payments");
    }
}
