using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.AftercareDb;

/// <inheritdoc />
public partial class _20261206175959_AddSnagPhotos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "photo_key",
            schema: "aftercare",
            table: "snag_timeline",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "photo_key",
            schema: "aftercare",
            table: "snag_timeline");
    }
}
