using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.AftercareDb;

/// <inheritdoc />
public partial class _20261206174500_InitialAftercare : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "aftercare");

        migrationBuilder.CreateTable(
            name: "handovers",
            schema: "aftercare",
            columns: table => new
            {
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                development_id = table.Column<Guid>(type: "uuid", nullable: false),
                site_manager = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                handed_over_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                defects_period_ends_on = table.Column<DateOnly>(type: "date", nullable: false),
                checklist = table.Column<List<string>>(type: "text[]", nullable: false),
                warranties = table.Column<List<string>>(type: "text[]", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_handovers", x => x.unit_id);
            });

        migrationBuilder.CreateTable(
            name: "outbox_messages",
            schema: "aftercare",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                attempts = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_outbox_messages", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "snags",
            schema: "aftercare",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                development_id = table.Column<Guid>(type: "uuid", nullable: false),
                area = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                visit_on = table.Column<DateOnly>(type: "date", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_snags", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "snag_timeline",
            schema: "aftercare",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                snag_id = table.Column<Guid>(type: "uuid", nullable: false),
                at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                actor_role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                actor_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                from_state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                to_state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_snag_timeline", x => x.id);
                table.ForeignKey(
                    name: "fk_snag_timeline_snags_snag_id",
                    column: x => x.snag_id,
                    principalSchema: "aftercare",
                    principalTable: "snags",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_handovers_reservation_id",
            schema: "aftercare",
            table: "handovers",
            column: "reservation_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_handovers_tenant_id",
            schema: "aftercare",
            table: "handovers",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_unpublished",
            schema: "aftercare",
            table: "outbox_messages",
            column: "occurred_at",
            filter: "published_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_snag_timeline_snag_id_at",
            schema: "aftercare",
            table: "snag_timeline",
            columns: new[] { "snag_id", "at" });

        migrationBuilder.CreateIndex(
            name: "ix_snags_development_id_state",
            schema: "aftercare",
            table: "snags",
            columns: new[] { "development_id", "state" });

        migrationBuilder.CreateIndex(
            name: "ix_snags_reservation_id",
            schema: "aftercare",
            table: "snags",
            column: "reservation_id");

        migrationBuilder.CreateIndex(
            name: "ix_snags_tenant_id",
            schema: "aftercare",
            table: "snags",
            column: "tenant_id");

        // C10 Lab 3: the app role's grants, and tenant isolation on the tenant tables (the outbox is not tenant data).
        migrationBuilder.Sql("GRANT USAGE ON SCHEMA aftercare TO homebuild_app;");
        migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA aftercare TO homebuild_app;");
        migrationBuilder.Sql("ALTER DEFAULT PRIVILEGES IN SCHEMA aftercare GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO homebuild_app;");
        foreach (var rls in new[] { "handovers", "snags", "snag_timeline" })
        {
            migrationBuilder.Sql($"ALTER TABLE aftercare.{rls} ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql($"ALTER TABLE aftercare.{rls} FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql($"CREATE POLICY tenant_isolation ON aftercare.{rls} USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "handovers",
            schema: "aftercare");

        migrationBuilder.DropTable(
            name: "outbox_messages",
            schema: "aftercare");

        migrationBuilder.DropTable(
            name: "snag_timeline",
            schema: "aftercare");

        migrationBuilder.DropTable(
            name: "snags",
            schema: "aftercare");
    }
}
