using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;
using Microsoft.EntityFrameworkCore;
using HomeBuild.Api.Tenancy;
using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 6 acceptance test: each hot query's plan uses the index added for it.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class SlowQueryTests(PostgresFixture postgres)
{
    private static readonly DevelopmentId Riverside = new(Guid.Parse("0199a4f0-0000-7000-8000-000000000001"));

    // C3 Lab 7: a tenant's context, so each query carries the tenant filter as it does in the app.
    private static SalesDbContext Sales(string cs) =>
        new(new DbContextOptionsBuilder<SalesDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options, new TenantContext { TenantId = Tenants.Demo });

    // Rows spread over 20 tenants; the demo tenant is one of them.
    private const string TenantOf = "(CASE WHEN g % 20 = 0 THEN '0199a4f0-0000-7000-8003-000000000001' ELSE '0199a4f0-0000-7000-8004-' || lpad((g % 20)::text, 12, '0') END)::uuid";

    // A volume like the Lab 4 seed's, so the planner has a reason to prefer an index: 50,000 units and 200,000 reservations.
    private static async Task FillAsync(string cs)
    {
        await using var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync(TestContext.Current!.Execution.CancellationToken);
        await using var fill = new NpgsqlCommand($$"""
            INSERT INTO sales.units (id, development_id, plot_number, status, price_amount, price_currency, tenant_id)
            SELECT gen_random_uuid(), ('00000000-0000-7000-8000-' || lpad((g % 200)::text, 12, '0'))::uuid, g, (ARRAY['Available','Reserved','Sold'])[1 + g % 3], 250000, 'GBP', {{TenantOf}}
            FROM generate_series(1, 50000) g;
            INSERT INTO sales.reservations (id, unit_id, buyer_id, reserved_at, expires_at, state, deposit_amount, deposit_currency, tenant_id)
            SELECT gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), now() - g * interval '1 minute', now() - g * interval '1 minute' + interval '7 days',
                   CASE WHEN g % 10 = 0 THEN 'Held|' ELSE 'Expired|' END || to_char(now(), 'YYYY-MM-DD"T"HH24:MI:SS"+00:00"'), 1000, 'GBP', {{TenantOf}}
            FROM generate_series(1, 200000) g;
            ANALYZE sales.units; ANALYZE sales.reservations;
            """, connection);
        fill.CommandTimeout = 120;
        await fill.ExecuteNonQueryAsync(TestContext.Current!.Execution.CancellationToken);
    }

    // EXPLAIN through SqlQueryRaw<string>, with the query's own SQL and parameters (CreateDbCommand).
    private static async Task<string> ExplainAsync<T>(SalesDbContext db, IQueryable<T> query)
    {
        await using var command = query.CreateDbCommand();
        var parameters = command.Parameters.Cast<NpgsqlParameter>().Select(p => (object)new NpgsqlParameter(p.ParameterName, p.Value)).ToArray();
        // EF1003 flags the concatenation; the text is EF's own generated SQL, and the values stay parameters.
#pragma warning disable EF1003
        var lines = await db.Database.SqlQueryRaw<string>("EXPLAIN " + command.CommandText, parameters).ToListAsync(TestContext.Current!.Execution.CancellationToken);
#pragma warning restore EF1003
        return string.Join('\n', lines);
    }

    [Test]
    public async Task Each_hot_query_uses_its_index()
    {
        var cs = await postgres.NewDatabaseAsync();
        await FillAsync(cs);
        await using var db = Sales(cs);

        var units = await ExplainAsync(db, db.UnitsByDevelopmentAndStatus(Riverside, UnitStatus.Available));
        var expiring = await ExplainAsync(db, db.HeldExpiringWithinAnHour(DateTimeOffset.UtcNow));
        var buyer = await ExplainAsync(db, db.BuyerReservations(new BuyerId(Guid.NewGuid())));

        await Assert.That(units).Contains("ix_units_development_id_status");
        await Assert.That(expiring).Contains("ix_reservations_expires_at_held");
        await Assert.That(buyer).Contains("ix_reservations_buyer_id_reserved_at");
    }
}
