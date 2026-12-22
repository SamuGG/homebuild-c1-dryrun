using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261222082614_DropPlotNumber : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The last step of the plot_number rename: no running version reads or writes it since ContractPlotNumber.
        // Not in the model any more (the mapping went with the contract step), so EF has nothing to generate.
        migrationBuilder.Sql("ALTER TABLE catalogue.units DROP COLUMN plot_number;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE catalogue.units ADD COLUMN plot_number integer;");
        migrationBuilder.Sql("UPDATE catalogue.units SET plot_number = plot_reference;");
    }
}
