using System.Net;
using System.Net.Http.Json;

using Npgsql;

using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;

using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>Query performance over the seeded volume.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class PerformanceTests(PostgresFixture postgres)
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

    [Test]
    public async Task Development_page_issues_at_most_three_queries(CancellationToken cancellationToken)
    {
        var (factory, counter) = await CountingApiAsync();
        using var _ = factory;
        using var client = factory.CreateClient();
        counter.Reset();

        using var response = await client.GetAsync($"/v1/developments/{Riverside}/page", cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(counter.Count <= 3).IsTrue().Because($"{counter.Count} queries:\n{string.Join("\n---\n", counter.Commands)}");
    }
}