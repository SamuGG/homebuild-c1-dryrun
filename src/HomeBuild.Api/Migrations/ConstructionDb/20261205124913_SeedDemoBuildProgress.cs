using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.ConstructionDb;

/// <inheritdoc />
public partial class _20261205124913_SeedDemoBuildProgress : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // C7 Lab 1: replaces C5's in-memory read model. The demo tenant's six units, each further along than the last
        // (0, 2, 3, 5, 7 and 8 milestones completed); planned a month apart from June 2026, completed three days after plan.
        migrationBuilder.Sql("""
            INSERT INTO construction.build_progress (unit_id, development_id, tenant_id, milestones)
            SELECT u.unit_id, u.development_id, '0199a4f0-0000-7000-8003-000000000001',
                   (SELECT jsonb_agg(jsonb_build_object(
                        'Milestone', m.name,
                        'Status', CASE WHEN (m.n - 1) < u.done THEN 'Completed' WHEN (m.n - 1) = u.done THEN 'InProgress' ELSE 'NotStarted' END,
                        'PlannedOn', to_char(date '2026-06-01' + make_interval(months => (m.n - 1)::int), 'YYYY-MM-DD'),
                        'CompletedAt', CASE WHEN (m.n - 1) < u.done THEN to_char((date '2026-06-04' + make_interval(months => (m.n - 1)::int)) AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"+00:00"') END,
                        'CompletedBy', CASE WHEN (m.n - 1) < u.done THEN 'site-manager' END) ORDER BY (m.n - 1))
                    FROM unnest(ARRAY['Foundations','Frame','Roof','FirstFix','Plastering','SecondFix','UtilitiesConnected','PracticalCompletion'])
                         WITH ORDINALITY AS m(name, n))
            FROM (VALUES
                ('0199a4f0-0000-7000-8001-000000000001'::uuid, '0199a4f0-0000-7000-8000-000000000001'::uuid, 0),
                ('0199a4f0-0000-7000-8001-000000000002'::uuid, '0199a4f0-0000-7000-8000-000000000001'::uuid, 2),
                ('0199a4f0-0000-7000-8001-000000000003'::uuid, '0199a4f0-0000-7000-8000-000000000001'::uuid, 3),
                ('0199a4f0-0000-7000-8001-000000000004'::uuid, '0199a4f0-0000-7000-8000-000000000002'::uuid, 5),
                ('0199a4f0-0000-7000-8001-000000000005'::uuid, '0199a4f0-0000-7000-8000-000000000002'::uuid, 7),
                ('0199a4f0-0000-7000-8001-000000000006'::uuid, '0199a4f0-0000-7000-8000-000000000002'::uuid, 8)
            ) AS u(unit_id, development_id, done);
            """);

    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DELETE FROM construction.build_progress WHERE tenant_id = '0199a4f0-0000-7000-8003-000000000001';");

    }
}
