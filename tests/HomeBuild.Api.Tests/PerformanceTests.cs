using System.Net;
using System.Net.Http.Json;
using Npgsql;
using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 4 acceptance tests.</summary>
public sealed class PerformanceTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Riverside = "0199a4f0-0000-7000-8000-000000000001";

    private async Task<(ApiFactory Factory, CommandCounter Counter)> CountingApiAsync()
    {
        var counter = new CommandCounter();
        var factory = await postgres.NewApiAsync(b => b.ConfigureServices(s =>
        {
            s.ConfigureDbContext<CatalogueDbContext>(o => o.AddInterceptors(counter));
            s.ConfigureDbContext<SalesDbContext>(o => o.AddInterceptors(counter));
        }));
        return (factory, counter);
    }

    [Fact]
    public async Task Development_page_issues_at_most_three_queries()
    {
        var (factory, counter) = await CountingApiAsync();
        using var _ = factory;
        using var client = factory.CreateClient();
        counter.Reset();

        using var response = await client.GetAsync($"/v1/developments/{Riverside}/page", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(counter.Count <= 3, $"{counter.Count} queries:\n{string.Join("\n---\n", counter.Commands)}");
    }

    [Fact]
    public async Task Expiry_updates_in_one_statement()
    {
        var (factory, counter) = await CountingApiAsync();
        using var _ = factory;
        using var client = factory.CreateClient();
        // Two reservations, then make them stale (their hold ran out two days ago).
        foreach (var plot in new[] { "1", "2" })
        {
            using var created = await client.PostAsJsonAsync($"/v1/units/0199a4f0-0000-7000-8001-00000000000{plot}/reservations",
                new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var stale = new NpgsqlCommand("UPDATE sales.reservations SET expires_at = now() - interval '2 days'", connection);
            await stale.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        counter.Reset();
        using var scope = factory.Services.CreateScope();
        // C3 Lab 7: outside a request nothing sets the tenant, and row-level security then shows no rows; a job runs per tenant.
        scope.ServiceProvider.GetRequiredService<HomeBuild.Api.Tenancy.TenantContext>().TenantId = HomeBuild.Api.Tenancy.Tenants.Demo;
        var (reservations, units) = await scope.ServiceProvider.GetRequiredService<ReservationExpiry>().ExpireStaleAsync(DateTimeOffset.UtcNow, TestContext.Current.CancellationToken);

        Assert.Equal((2, 2), (reservations, units));
        Assert.Single(counter.Commands, c => c.Contains("UPDATE sales.reservations", StringComparison.Ordinal));
        Assert.Single(counter.Commands, c => c.Contains("UPDATE sales.units", StringComparison.Ordinal));
        Assert.Equal(2, counter.Count);
    }
}
