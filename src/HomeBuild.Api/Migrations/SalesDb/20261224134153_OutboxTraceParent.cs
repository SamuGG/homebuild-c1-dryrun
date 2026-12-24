using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.SalesDb;

/// <inheritdoc />
public partial class _20261224134153_OutboxTraceParent : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "traceparent",
            schema: "sales",
            table: "outbox_messages",
            type: "character varying(55)",
            maxLength: 55,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "traceparent",
            schema: "sales",
            table: "outbox_messages");
    }
}
