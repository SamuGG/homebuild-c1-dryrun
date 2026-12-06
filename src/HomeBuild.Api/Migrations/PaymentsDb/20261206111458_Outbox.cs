using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.PaymentsDb;

/// <inheritdoc />
public partial class _20261206111458_Outbox : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // C9 Lab 2: Payments' outbox. PaymentsDbContext's model lives in HomeBuild.Payments.Infrastructure, which can't map the
        // API's OutboxMessage, so the table is written here as the other outboxes are generated (no row-level security: the
        // relay reads every tenant's rows). homebuild_app gets it through the schema's default privileges.
        migrationBuilder.Sql("""
            CREATE TABLE payments.outbox_messages (
                id uuid NOT NULL CONSTRAINT pk_outbox_messages PRIMARY KEY,
                type character varying(64) NOT NULL,
                payload jsonb NOT NULL,
                tenant_id uuid NOT NULL,
                occurred_at timestamp with time zone NOT NULL,
                published_at timestamp with time zone NULL,
                attempts integer NOT NULL);
            CREATE INDEX ix_outbox_messages_unpublished ON payments.outbox_messages (occurred_at) WHERE published_at IS NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("DROP TABLE payments.outbox_messages;");
}
