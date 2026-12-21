using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261221190502_RenamePlotNumberToPlotReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "plot_number",
            schema: "catalogue",
            table: "units",
            newName: "plot_reference");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "plot_reference",
            schema: "catalogue",
            table: "units",
            newName: "plot_number");
    }
}
