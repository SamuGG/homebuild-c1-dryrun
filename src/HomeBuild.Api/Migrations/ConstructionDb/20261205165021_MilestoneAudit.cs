using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.ConstructionDb;

/// <inheritdoc />
public partial class _20261205165021_MilestoneAudit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "milestone_audit",
            schema: "construction",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                milestone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                actor = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                old_completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                new_completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_milestone_audit", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_milestone_audit_tenant_id",
            schema: "construction",
            table: "milestone_audit",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_milestone_audit_unit_id",
            schema: "construction",
            table: "milestone_audit",
            column: "unit_id");

        // C7 Lab 4: tenant isolation as for the other Construction tables. The app may add audit rows but never change them.
        migrationBuilder.Sql("ALTER TABLE construction.milestone_audit ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("ALTER TABLE construction.milestone_audit FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql("CREATE POLICY tenant_isolation ON construction.milestone_audit USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
        migrationBuilder.Sql("REVOKE UPDATE, DELETE ON construction.milestone_audit FROM homebuild_app;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "milestone_audit",
            schema: "construction");
    }
}
