using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261221220626_ContractPlotNumber : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // This version no longer writes plot_number, but the switch version still serving does, and reads only
        // plot_reference. So the column stays, nullable and unchecked; DropPlotNumber removes it once no version uses it.
        migrationBuilder.DropCheckConstraint(name: "ck_units_plot_reference_matches", schema: "catalogue", table: "units");
        migrationBuilder.Sql("ALTER TABLE catalogue.units ALTER COLUMN plot_number DROP NOT NULL;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("UPDATE catalogue.units SET plot_number = plot_reference WHERE plot_number IS NULL;");
        migrationBuilder.Sql("ALTER TABLE catalogue.units ALTER COLUMN plot_number SET NOT NULL;");
        migrationBuilder.Sql("ALTER TABLE catalogue.units ADD CONSTRAINT ck_units_plot_reference_matches CHECK (plot_reference IS NOT NULL AND plot_reference = plot_number);");
    }
}