using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.ConstructionDb;

/// <inheritdoc />
public partial class _20261205165240_SiteDiary : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "diary_entries",
            schema: "construction",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                weather = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                photo_keys = table.Column<List<string>>(type: "text[]", nullable: false),
                written_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                written_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_diary_entries", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_diary_entries_tenant_id",
            schema: "construction",
            table: "diary_entries",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_diary_entries_unit_id",
            schema: "construction",
            table: "diary_entries",
            column: "unit_id");

        // C7 Lab 4: tenant isolation as for the other Construction tables.
        migrationBuilder.Sql("ALTER TABLE construction.diary_entries ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("ALTER TABLE construction.diary_entries FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("CREATE POLICY tenant_isolation ON construction.diary_entries USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "diary_entries",
            schema: "construction");
    }
}
