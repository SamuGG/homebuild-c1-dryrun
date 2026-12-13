// C12 Lab 5 quick win and Break: one statement succeeds, then the migration fails. Removed after the run.
using HomeBuild.Api.Modules.Catalogue;

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace HomeBuild.Api.Migrations;

[DbContext(typeof(CatalogueDbContext))]
[Migration("20261213150000_Lab5FailingMigration")]
public sealed class Lab5FailingMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE TABLE catalogue.lab5_probe (id int PRIMARY KEY);");
        migrationBuilder.Sql("DO $$ BEGIN RAISE EXCEPTION 'C12 Lab 5: this migration fails on purpose'; END $$;");
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE IF EXISTS catalogue.lab5_probe;");
}
