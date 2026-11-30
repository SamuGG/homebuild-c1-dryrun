using System.Net.Http.Json;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 5 acceptance tests: full-text search over the migrated fixed units.</summary>
public sealed class SearchTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed record Hit(Guid Id, int PlotNumber, string Name, string Description);

    [Fact]
    public async Task Search_matches_stemmed_words()
    {
        await using var api = await postgres.NewApiAsync();
        var client = api.CreateClient();

        // "balconies" stems to "balconi", matching "balcony" and "balconies" in the descriptions.
        var hits = await client.GetFromJsonAsync<List<Hit>>("/v1/units/search?q=balconies", TestContext.Current.CancellationToken);

        Assert.NotNull(hits);
        Assert.Equal(3, hits.Count);
        Assert.All(hits, h => Assert.Contains("balcon", h.Description, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Search_with_no_matches_returns_an_empty_list()
    {
        await using var api = await postgres.NewApiAsync();
        var client = api.CreateClient();

        var hits = await client.GetFromJsonAsync<List<Hit>>("/v1/units/search?q=helicopter", TestContext.Current.CancellationToken);

        Assert.NotNull(hits);
        Assert.Empty(hits);
    }
}
