using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.SalesDb;

/// <inheritdoc />
public partial class _20261130101850_InitialSales : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "sales");

        migrationBuilder.CreateTable(
            name: "reservations",
            schema: "sales",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                reserved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                state = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true, computedColumnSql: "lower(split_part(state, '|', 1))", stored: true),
                deposit_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                deposit_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_reservations", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "units",
            schema: "sales",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                development_id = table.Column<Guid>(type: "uuid", nullable: false),
                plot_number = table.Column<int>(type: "integer", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                price_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                price_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_units", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_reservations_unit_id",
            schema: "sales",
            table: "reservations",
            column: "unit_id");

            // C3 Lab 1: Sales' copy of C2's six units, seeded with Catalogue's (same IDs).
            migrationBuilder.InsertData(
                schema: "sales",
                table: "units",
                columns: new[] { "id", "development_id", "plot_number", "price_amount", "price_currency", "status" },
                values: new object[,]
                {
                    { new Guid("0199a4f0-0000-7000-8001-000000000001"), new Guid("0199a4f0-0000-7000-8000-000000000001"), 1, 250000m, "GBP", "Available" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000002"), new Guid("0199a4f0-0000-7000-8000-000000000001"), 2, 265000m, "GBP", "Available" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000003"), new Guid("0199a4f0-0000-7000-8000-000000000001"), 3, 280000m, "GBP", "Available" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000004"), new Guid("0199a4f0-0000-7000-8000-000000000002"), 1, 310000m, "GBP", "Available" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000005"), new Guid("0199a4f0-0000-7000-8000-000000000002"), 2, 325000m, "GBP", "Available" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000006"), new Guid("0199a4f0-0000-7000-8000-000000000002"), 3, 340000m, "GBP", "Available" },
                });

    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "reservations",
            schema: "sales");

        migrationBuilder.DropTable(
            name: "units",
            schema: "sales");
    }
}
