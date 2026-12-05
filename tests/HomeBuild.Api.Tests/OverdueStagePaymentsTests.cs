using System.Net.Http.Json;
using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C7 Lab 6 comparison feature, through the host: the EF adapter's query and the endpoint.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class OverdueStagePaymentsTests(PostgresFixture postgres)
{
    private sealed record Overdue(Guid UnitId, string Milestone, decimal Amount, string Currency, int DaysOverdue);

    [Test]
    [AsStaff("admin")]
    public async Task Admin_lists_overdue_stage_payments(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        await using (var connection = new NpgsqlConnection(api.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var seed = new NpgsqlCommand("""
                INSERT INTO payments.stage_payments_due (unit_id, milestone, amount, currency, due_from, paid_at, tenant_id) VALUES
                  ('0199a4f0-0000-7000-8001-000000000002', 'Frame', 53000, 'GBP', now() - interval '40 days', NULL, '0199a4f0-0000-7000-8003-000000000001'),
                  ('0199a4f0-0000-7000-8001-000000000002', 'Roof', 79500, 'GBP', now() - interval '3 days', NULL, '0199a4f0-0000-7000-8003-000000000001'),
                  ('0199a4f0-0000-7000-8001-000000000003', 'Frame', 50000, 'GBP', now() - interval '90 days', now(), '0199a4f0-0000-7000-8003-000000000001')
                """, connection);
            await seed.ExecuteNonQueryAsync(cancellationToken);
        }

        using var client = api.CreateClient();
        var overdue = await client.GetFromJsonAsync<Overdue[]>("/v2/payments/overdue", cancellationToken);

        await Assert.That(overdue!.Select(o => (o.Milestone, o.Amount, o.DaysOverdue))).IsEquivalentTo([("Frame", 53_000m, 12)]);
    }
}
