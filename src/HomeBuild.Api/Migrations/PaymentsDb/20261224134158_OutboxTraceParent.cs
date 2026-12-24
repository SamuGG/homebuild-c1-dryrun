using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.PaymentsDb;

/// <inheritdoc />
public partial class _20261224134158_OutboxTraceParent : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        // By hand, as the table is: PaymentsDbContext's model can't map the outbox.
        migrationBuilder.Sql("ALTER TABLE payments.outbox_messages ADD COLUMN traceparent character varying(55) NULL;");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("ALTER TABLE payments.outbox_messages DROP COLUMN traceparent;");
}
