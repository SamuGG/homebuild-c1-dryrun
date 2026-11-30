using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.TenancyDb;

/// <inheritdoc />
public partial class _20261130154641_TenantMemberships : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "tenancy");

        migrationBuilder.CreateTable(
            name: "tenant_memberships",
            schema: "tenancy",
            columns: table => new
            {
                sub = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                roles = table.Column<List<string>>(type: "text[]", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tenant_memberships", x => x.sub);
            });

            // The app role reads memberships to find a user's tenant; nothing in the app writes them (scripts do, as the owner).
            // The role normally exists already (C3 Lab 7's migrations); create it here too, so this context migrates on its own.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'homebuild_app') THEN
                        CREATE ROLE homebuild_app NOLOGIN;
                    END IF;
                EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
                END $$;
                """);
            migrationBuilder.Sql("GRANT USAGE ON SCHEMA tenancy TO homebuild_app;");
            migrationBuilder.Sql("GRANT SELECT ON tenancy.tenant_memberships TO homebuild_app;");
        }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "tenant_memberships",
            schema: "tenancy");
    }
}
