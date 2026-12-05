using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.PaymentsDb;

/// <inheritdoc />
public partial class _20261205205736_LatePaymentRefunds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "payment_intent_id",
            schema: "payments",
            table: "deposits",
            type: "character varying(255)",
            maxLength: 255,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "refunds",
            schema: "payments",
            columns: table => new
            {
                session_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                payment_intent_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                amount_minor = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                stripe_refund_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_refunds", x => x.session_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_refunds_reservation_id",
            schema: "payments",
            table: "refunds",
            column: "reservation_id");

        migrationBuilder.CreateIndex(
            name: "ix_refunds_tenant_id",
            schema: "payments",
            table: "refunds",
            column: "tenant_id");

        // C8 Lab 5: refunds are tenant data, like deposits.
        migrationBuilder.Sql("ALTER TABLE payments.refunds ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("ALTER TABLE payments.refunds FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("CREATE POLICY tenant_isolation ON payments.refunds USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "refunds",
            schema: "payments");

        migrationBuilder.DropColumn(
            name: "payment_intent_id",
            schema: "payments",
            table: "deposits");
    }
}
