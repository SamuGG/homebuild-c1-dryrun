using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.SalesDb;

/// <inheritdoc />
public partial class _20261221200345_BackfillPlotReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Copies plot_number into plot_reference in batches of 1,000 rows, each committed on its own, so no batch holds
        // row locks for long while the API keeps serving. Only rows still NULL are touched: running it again changes
        // nothing, and a run that stops part-way carries on where it stopped. No transaction, as COMMIT inside DO needs.
        // units is under forced row-level security and the migrator is not a superuser, so it works through one tenant
        // at a time: those with members, and the demo tenant the seed data uses (memberships may not exist yet on a new
        // database). A row this misses stays NULL and makes the contract step's SET NOT NULL fail.
        migrationBuilder.Sql(
            """
            DO $$
            DECLARE
                tenant uuid;
                updated integer;
            BEGIN
                FOR tenant IN EXECUTE
                    'SELECT ''0199a4f0-0000-7000-8003-000000000001''::uuid'
                    || CASE WHEN to_regclass('tenancy.memberships') IS NULL THEN '' ELSE ' UNION SELECT tenant_id FROM tenancy.memberships' END
                LOOP
                    PERFORM set_config('app.tenant_id', tenant::text, false);
                    LOOP
                        UPDATE sales.units SET plot_reference = plot_number
                        WHERE id IN (SELECT id FROM sales.units WHERE plot_reference IS NULL LIMIT 1000);
                        GET DIAGNOSTICS updated = ROW_COUNT;
                        COMMIT;
                        EXIT WHEN updated = 0;
                    END LOOP;
                END LOOP;
                PERFORM set_config('app.tenant_id', '', false);
            END
            $$;
            """,
            suppressTransaction: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to undo: ExpandPlotReference's Down drops the column.
    }
}
