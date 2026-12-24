using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Workers.Migrations;

/// <inheritdoc />
public partial class _20261224134141_OutboxTraceParent : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "traceparent",
            schema: "contracts",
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
            schema: "contracts",
            table: "outbox_messages");
    }
}
