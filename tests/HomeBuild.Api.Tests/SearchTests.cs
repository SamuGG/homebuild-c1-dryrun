using System.Net.Http.Json;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 5 acceptance tests: full-text search over the migrated fixed units.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class SearchTests(PostgresFixture postgres)
{
    private sealed record Hit(Guid Id, int PlotNumber, string Name, string Description);

    [Test]
    public async Task Search_matches_stemmed_words(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        var client = api.CreateClient();

        // "balconies" stems to "balconi", matching "balcony" and "balconies" in the descriptions.
        var hits = await client.GetFromJsonAsync<List<Hit>>("/v1/units/search?q=balconies", cancellationToken);

        await Assert.That(hits).IsNotNull();
        await Assert.That(hits.Count).IsEqualTo(3);
        foreach (var hit in hits)
        {
            await Assert.That(hit.Description).Contains("balcon");
        }
    }

    [Test]
    public async Task Search_with_no_matches_returns_an_empty_list(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        var client = api.CreateClient();

        var hits = await client.GetFromJsonAsync<List<Hit>>("/v1/units/search?q=helicopter", cancellationToken);

        await Assert.That(hits).IsNotNull();
        await Assert.That(hits).IsEmpty();
    }
}
