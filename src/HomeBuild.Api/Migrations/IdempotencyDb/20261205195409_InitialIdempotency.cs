using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.IdempotencyDb;

/// <inheritdoc />
public partial class _20261205195409_InitialIdempotency : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "idempotency");

        migrationBuilder.CreateTable(
            name: "idempotency_keys",
            schema: "idempotency",
            columns: table => new
            {
                caller = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                key = table.Column<Guid>(type: "uuid", nullable: false),
                fingerprint = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                response_status = table.Column<int>(type: "integer", nullable: true),
                response_content_type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                response_location = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                response_body = table.Column<byte[]>(type: "bytea", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_idempotency_keys", x => new { x.caller, x.key });
            });

        migrationBuilder.CreateIndex(
            name: "ix_idempotency_keys_expires_at",
            schema: "idempotency",
            table: "idempotency_keys",
            column: "expires_at");

        // The app role (C3 Lab 7) reads and writes keys; no RLS: keys are scoped to the caller, not the tenant.
        migrationBuilder.Sql("GRANT USAGE ON SCHEMA idempotency TO homebuild_app;");
        migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA idempotency TO homebuild_app;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "idempotency_keys",
            schema: "idempotency");
    }
}
