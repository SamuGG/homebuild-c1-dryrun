using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261221203901_SwitchToPlotReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Confirms every row matches before reads move to plot_reference, and keeps it so while both columns are
        // written. NOT VALID adds it without reading the table; VALIDATE then reads every row (no row-level security
        // for constraints) without blocking writes; SET NOT NULL uses the valid check instead of scanning again.
        // A row the backfill missed fails here, and the migration with it, before any code reads the new column.
        migrationBuilder.Sql("ALTER TABLE catalogue.units ADD CONSTRAINT ck_units_plot_reference_matches CHECK (plot_reference IS NOT NULL AND plot_reference = plot_number) NOT VALID;");
        migrationBuilder.Sql("ALTER TABLE catalogue.units VALIDATE CONSTRAINT ck_units_plot_reference_matches;");
        migrationBuilder.Sql("ALTER TABLE catalogue.units ALTER COLUMN plot_reference SET NOT NULL;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_units_plot_reference_matches",
            schema: "catalogue",
            table: "units");

        migrationBuilder.AlterColumn<int>(
            name: "plot_reference",
            schema: "catalogue",
            table: "units",
            type: "integer",
            nullable: true,
            oldClrType: typeof(int),
            oldType: "integer");
    }
}
