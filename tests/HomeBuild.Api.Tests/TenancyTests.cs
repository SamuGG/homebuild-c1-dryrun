using System.Net;

using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>Query filters (layer 1) and row-level security (layer 2).</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class TenancyTests(PostgresFixture postgres)
{
    private static readonly Guid TenantB = Guid.Parse("0199a4f0-0000-7000-8004-0000000000bb");
    private static readonly Guid DevelopmentB = Guid.Parse("0199a4f0-0000-7000-8000-0000000000bb");
    private static readonly Guid UnitB = Guid.Parse("0199a4f0-0000-7000-8001-0000000000bb");

    private sealed record DevelopmentItem(Guid Id, string Name);

    private sealed record DevelopmentPage(List<DevelopmentItem> Items, int Total);

    // Tenant B's development and unit, written as the owner (a superuser in the container, so RLS doesn't stop it).
    private static async Task AddTenantBAsync(string ownerConnection)
    {
        await using var connection = new NpgsqlConnection(ownerConnection);
        await connection.OpenAsync(TestContext.Current!.Execution.CancellationToken);
        await using var insert = new NpgsqlCommand("""
            INSERT INTO catalogue.developments (id, name, deposit_strategy, tenant_id) VALUES (@dev, 'Tenant B Heights', 'fixed', @tenant);
            INSERT INTO catalogue.units (id, development_id, plot_reference, price_amount, price_currency, name, description, tenant_id)
            VALUES (@unit, @dev, 1, 300000, 'GBP', 'Plot 1, Tenant B Heights', 'A home with a balcony.', @tenant);
            INSERT INTO sales.units (id, development_id, plot_reference, status, price_amount, price_currency, tenant_id)
            VALUES (@unit, @dev, 1, 'Available', 300000, 'GBP', @tenant);
            """, connection);
        insert.Parameters.AddWithValue("dev", DevelopmentB);
        insert.Parameters.AddWithValue("unit", UnitB);
        insert.Parameters.AddWithValue("tenant", TenantB);
        await insert.ExecuteNonQueryAsync(TestContext.Current!.Execution.CancellationToken);
    }

    private static async Task<long> CountUnitsAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current!.Execution.CancellationToken);
        await using var count = new NpgsqlCommand("SELECT count(*) FROM catalogue.units", connection);
        return (long)(await count.ExecuteScalarAsync(TestContext.Current!.Execution.CancellationToken))!;
    }

    [Test]
    public async Task Tenant_A_cannot_read_tenant_B_units_through_the_API(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        await AddTenantBAsync(api.ConnectionString);
        // The header names the tenant only for anonymous callers, so these clients are anonymous.
        using var demo = api.CreateClient();
        demo.DefaultRequestHeaders.Authorization = null;
        using var b = api.CreateClient();
        b.DefaultRequestHeaders.Authorization = null;
        b.DefaultRequestHeaders.Remove("X-Tenant-Id");
        b.DefaultRequestHeaders.Add("X-Tenant-Id", TenantB.ToString());

        using var other = await demo.GetAsync($"/v1/units/{UnitB}", cancellationToken);
        using var own = await b.GetAsync($"/v1/units/{UnitB}", cancellationToken);
        var demoPage = await demo.GetFromJsonAsync<DevelopmentPage>("/v1/developments", cancellationToken);
        var bPage = await b.GetFromJsonAsync<DevelopmentPage>("/v1/developments", cancellationToken);
        var demoCounts = await demo.GetFromJsonAsync<AvailableCount[]>("/v1/developments/available-units", cancellationToken);
        var bCounts = await b.GetFromJsonAsync<AvailableCount[]>("/v1/developments/available-units", cancellationToken);

        await Assert.That(other.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(own.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(demoPage!.Items).DoesNotContain(d => d.Id == DevelopmentB);
        await Assert.That(bPage!.Items.Select(d => d.Id)).IsEquivalentTo([DevelopmentB]);
        await Assert.That(demoCounts!).IsNotEmpty();
        await Assert.That(demoCounts!).DoesNotContain(c => c.DevelopmentId == DevelopmentB);
        await Assert.That(bCounts!).IsEquivalentTo([new AvailableCount(DevelopmentB, 1)]);
    }

    [Test]
    public async Task IgnoreQueryFilters_still_returns_only_current_tenant_rows(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        await AddTenantBAsync(api.ConnectionString);
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = Tenants.Demo;
        var db = scope.ServiceProvider.GetRequiredService<CatalogueDbContext>();

        // Layer 1 switched off, and raw SQL that no filter sees: RLS still limits both to the demo tenant's six units.
        var unfiltered = await db.Units.IgnoreQueryFilters().CountAsync(cancellationToken);
        var raw = await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM catalogue.units").SingleAsync(cancellationToken);

        await Assert.That(unfiltered).IsEqualTo(6);
        await Assert.That(raw).IsEqualTo(6);
    }

    [Test]
    public async Task Missing_tenant_setting_returns_no_rows()
    {
        await using var api = await postgres.NewApiAsync();

        // The app role, no app.tenant_id: the policy compares with NULL, so nothing matches (and nothing errors).
        await Assert.That(await CountUnitsAsync(api.AppConnectionString)).IsEqualTo(0);
        await Assert.That(await CountUnitsAsync(api.ConnectionString)).IsEqualTo(6);
    }

    [Test]
    public async Task Pooled_connection_does_not_keep_previous_tenant(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        // One pooled connection, and no reset when it goes back: a session-level setting would survive into the next use.
        var pooled = new NpgsqlConnectionStringBuilder(api.AppConnectionString) { MaxPoolSize = 1, NoResetOnClose = true }.ConnectionString;
        var options = new DbContextOptionsBuilder<CatalogueDbContext>().UseNpgsql(pooled).UseSnakeCaseNamingConvention();
        var tenant = new TenantContext { TenantId = Tenants.Demo };
        options.AddInterceptors(new TenantTransactionInterceptor(tenant), new TenantCommandInterceptor(tenant));
        await using (var db = new CatalogueDbContext(options.Options, tenant))
        {
            await Assert.That(await db.Units.CountAsync(cancellationToken)).IsEqualTo(6);
        }

        // The same physical connection, with no tenant this time.
        await using var connection = new NpgsqlConnection(pooled);
        await connection.OpenAsync(cancellationToken);
        await using var check = new NpgsqlCommand("SELECT coalesce(current_setting('app.tenant_id', true), ''), (SELECT count(*) FROM catalogue.units)", connection);
        await using var reader = await check.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);

        await Assert.That(reader.GetString(0)).IsEqualTo("");
        await Assert.That(reader.GetInt64(1)).IsEqualTo(0);
    }

    private sealed record AvailableCount(Guid DevelopmentId, int Available);
}