using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261205145139_StageSchedule : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "stage_schedule",
            schema: "catalogue",
            table: "developments",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "percentage");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "stage_schedule",
            schema: "catalogue",
            table: "developments");
    }
}
