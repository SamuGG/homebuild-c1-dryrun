using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261130104823_DevelopmentNavigations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "development_id",
            schema: "catalogue",
            table: "unit_prices",
            type: "uuid",
            nullable: true);

        // Backfill: each price row belongs to its unit's development.
            migrationBuilder.Sql("UPDATE catalogue.unit_prices p SET development_id = u.development_id FROM catalogue.units u WHERE u.id = p.unit_id;");

            migrationBuilder.CreateIndex(
            name: "ix_unit_prices_development_id",
            schema: "catalogue",
            table: "unit_prices",
            column: "development_id");

        migrationBuilder.AddForeignKey(
            name: "fk_unit_prices_developments_development_id",
            schema: "catalogue",
            table: "unit_prices",
            column: "development_id",
            principalSchema: "catalogue",
            principalTable: "developments",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "fk_units_developments_development_id",
            schema: "catalogue",
            table: "units",
            column: "development_id",
            principalSchema: "catalogue",
            principalTable: "developments",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_unit_prices_developments_development_id",
            schema: "catalogue",
            table: "unit_prices");

        migrationBuilder.DropForeignKey(
            name: "fk_units_developments_development_id",
            schema: "catalogue",
            table: "units");

        migrationBuilder.DropIndex(
            name: "ix_unit_prices_development_id",
            schema: "catalogue",
            table: "unit_prices");

        migrationBuilder.DropColumn(
            name: "development_id",
            schema: "catalogue",
            table: "unit_prices");
    }
}
