using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261130110115_UnitKeysetIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
            // EF Core cannot index a complex-type column, so the keyset index is plain SQL (C3 Lab 5).
            migrationBuilder.Sql("CREATE INDEX ix_units_development_id_price_amount_id ON catalogue.units (development_id, price_amount, id);");
        }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
            migrationBuilder.Sql("DROP INDEX catalogue.ix_units_development_id_price_amount_id;");
        }
}
