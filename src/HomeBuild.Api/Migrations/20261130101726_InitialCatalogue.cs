using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261130101726_InitialCatalogue : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "catalogue");

        migrationBuilder.CreateTable(
            name: "developments",
            schema: "catalogue",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                deposit_strategy = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_developments", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "units",
            schema: "catalogue",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                development_id = table.Column<Guid>(type: "uuid", nullable: false),
                plot_number = table.Column<int>(type: "integer", nullable: false),
                price_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                price_currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                specification = table.Column<string>(type: "jsonb", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_units", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_units_development_id",
            schema: "catalogue",
            table: "units",
            column: "development_id");

            // C3 Lab 1: C2's fixed rows, so every way of building the database has them.
            migrationBuilder.InsertData(
                schema: "catalogue",
                table: "developments",
                columns: new[] { "id", "name", "deposit_strategy" },
                values: new object[,]
                {
                    { new Guid("0199a4f0-0000-7000-8000-000000000001"), "Riverside Gardens", "fixed" },
                    { new Guid("0199a4f0-0000-7000-8000-000000000002"), "Orchard Fields", "percentage" },
                });

            migrationBuilder.InsertData(
                schema: "catalogue",
                table: "units",
                columns: new[] { "id", "development_id", "plot_number", "price_amount", "price_currency", "specification" },
                columnTypes: new[] { "uuid", "uuid", "integer", "numeric(12,2)", "character varying(3)", "jsonb" },
                values: new object[,]
                {
                    { new Guid("0199a4f0-0000-7000-8001-000000000001"), new Guid("0199a4f0-0000-7000-8000-000000000001"), 1, 250000m, "GBP", "{\"Bedrooms\":3,\"Bathrooms\":2,\"Balcony\":true,\"Finishes\":[\"oak floors\",\"quartz worktops\"]}" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000002"), new Guid("0199a4f0-0000-7000-8000-000000000001"), 2, 265000m, "GBP", "{\"Bedrooms\":3,\"Bathrooms\":2,\"Balcony\":false,\"Finishes\":[\"oak floors\"]}" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000003"), new Guid("0199a4f0-0000-7000-8000-000000000001"), 3, 280000m, "GBP", "{\"Bedrooms\":4,\"Bathrooms\":2,\"Balcony\":true,\"Finishes\":[\"stone floors\"]}" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000004"), new Guid("0199a4f0-0000-7000-8000-000000000002"), 1, 310000m, "GBP", "{\"Bedrooms\":2,\"Bathrooms\":1,\"Balcony\":false,\"Finishes\":[]}" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000005"), new Guid("0199a4f0-0000-7000-8000-000000000002"), 2, 325000m, "GBP", "{\"Bedrooms\":3,\"Bathrooms\":2,\"Balcony\":true,\"Finishes\":[\"oak floors\"]}" },
                    { new Guid("0199a4f0-0000-7000-8001-000000000006"), new Guid("0199a4f0-0000-7000-8000-000000000002"), 3, 340000m, "GBP", "{\"Bedrooms\":4,\"Bathrooms\":3,\"Balcony\":true,\"Finishes\":[\"quartz worktops\"]}" },
                });

    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "developments",
            schema: "catalogue");

        migrationBuilder.DropTable(
            name: "units",
            schema: "catalogue");
    }
}
