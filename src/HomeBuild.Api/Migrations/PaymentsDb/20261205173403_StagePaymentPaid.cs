using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.PaymentsDb;

/// <inheritdoc />
public partial class _20261205173403_StagePaymentPaid : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "tenant_id",
            schema: "payments",
            table: "stage_payments_due",
            type: "uuid",
            nullable: false,
            defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid",
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "paid_at",
            schema: "payments",
            table: "stage_payments_due",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "payment_reference",
            schema: "payments",
            table: "stage_payments_due",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_stage_payments_due_paid_at",
            schema: "payments",
            table: "stage_payments_due",
            column: "paid_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_stage_payments_due_paid_at",
            schema: "payments",
            table: "stage_payments_due");

        migrationBuilder.DropColumn(
            name: "paid_at",
            schema: "payments",
            table: "stage_payments_due");

        migrationBuilder.DropColumn(
            name: "payment_reference",
            schema: "payments",
            table: "stage_payments_due");

        migrationBuilder.AlterColumn<Guid>(
            name: "tenant_id",
            schema: "payments",
            table: "stage_payments_due",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldDefaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid");
    }
}
