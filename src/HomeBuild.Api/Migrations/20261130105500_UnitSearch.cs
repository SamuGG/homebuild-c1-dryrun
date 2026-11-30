using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace HomeBuild.Api.Migrations;

/// <inheritdoc />
public partial class _20261130105500_UnitSearch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "description",
            schema: "catalogue",
            table: "units",
            type: "character varying(2000)",
            maxLength: 2000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "name",
            schema: "catalogue",
            table: "units",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<NpgsqlTsVector>(
            name: "search_vector",
            schema: "catalogue",
            table: "units",
            type: "tsvector",
            nullable: true)
            .Annotation("Npgsql:TsVectorConfig", "english")
            .Annotation("Npgsql:TsVectorProperties", new[] { "name", "description" });

        // C3 Lab 5: names and descriptions for C2's six fixed units.
            migrationBuilder.Sql("UPDATE catalogue.units SET name = 'Plot 1, Riverside Gardens', description = 'A three-bedroom home with oak floors, quartz worktops and a private balcony overlooking the river.' WHERE id = '0199a4f0-0000-7000-8001-000000000001';");
            migrationBuilder.Sql("UPDATE catalogue.units SET name = 'Plot 2, Riverside Gardens', description = 'A three-bedroom home with oak floors and a garden.' WHERE id = '0199a4f0-0000-7000-8001-000000000002';");
            migrationBuilder.Sql("UPDATE catalogue.units SET name = 'Plot 3, Riverside Gardens', description = 'A four-bedroom home with stone floors and two balconies.' WHERE id = '0199a4f0-0000-7000-8001-000000000003';");
            migrationBuilder.Sql("UPDATE catalogue.units SET name = 'Plot 1, Orchard Fields', description = 'A two-bedroom starter home next to the orchard.' WHERE id = '0199a4f0-0000-7000-8001-000000000004';");
            migrationBuilder.Sql("UPDATE catalogue.units SET name = 'Plot 2, Orchard Fields', description = 'A three-bedroom home with oak floors and a south-facing balcony.' WHERE id = '0199a4f0-0000-7000-8001-000000000005';");
            migrationBuilder.Sql("UPDATE catalogue.units SET name = 'Plot 3, Orchard Fields', description = 'A four-bedroom family home with quartz worktops and a roof terrace.' WHERE id = '0199a4f0-0000-7000-8001-000000000006';");

            migrationBuilder.CreateIndex(
            name: "ix_units_search_vector",
            schema: "catalogue",
            table: "units",
            column: "search_vector")
            .Annotation("Npgsql:IndexMethod", "GIN");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_units_search_vector",
            schema: "catalogue",
            table: "units");

        migrationBuilder.DropColumn(
            name: "description",
            schema: "catalogue",
            table: "units");

        migrationBuilder.DropColumn(
            name: "name",
            schema: "catalogue",
            table: "units");

        migrationBuilder.DropColumn(
            name: "search_vector",
            schema: "catalogue",
            table: "units");
    }
}
