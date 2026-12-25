using System.Text.Json;

namespace HomeBuild.Api.Tests;

[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class AvailableUnitsTests(PostgresFixture postgres)
{
    [Test]
    public async Task Counts_match_each_developments_units(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        var counts = (await client.GetFromJsonAsync<Count[]>("/v1/developments/available-units", cancellationToken))!.ToDictionary(c => c.DevelopmentId, c => c.Available);

        var developments = (await client.GetFromJsonAsync<JsonElement>("/v1/developments", cancellationToken)).GetProperty("items").EnumerateArray();
        var expected = new Dictionary<Guid, int>();
        foreach (var id in developments.Select(d => d.GetProperty("id").GetGuid()))
        {
            var units = await client.GetFromJsonAsync<JsonElement>($"/v1/developments/{id}/units?status=Available", cancellationToken);
            if (units.GetArrayLength() > 0)
            {
                expected[id] = units.GetArrayLength();
            }
        }

        await Assert.That(expected).IsNotEmpty();
        await Assert.That(counts).IsEquivalentTo(expected);
    }

    private sealed record Count(Guid DevelopmentId, int Available);
}