using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.SalesDb;

/// <inheritdoc />
public partial class _20261221190503_RenamePlotNumberToPlotReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "plot_number",
            schema: "sales",
            table: "units",
            newName: "plot_reference");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "plot_reference",
            schema: "sales",
            table: "units",
            newName: "plot_number");
    }
}
