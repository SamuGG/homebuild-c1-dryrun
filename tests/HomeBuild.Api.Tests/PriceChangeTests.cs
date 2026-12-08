using System.Net;
using System.Net.Http.Json;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C7 Lab 6 comparison feature, as a vertical slice: the edit records history, the slice lists it.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class PriceChangeTests(PostgresFixture postgres)
{
    private const string Riverside = "0199a4f0-0000-7000-8000-000000000001";
    private const string Plot1 = "0199a4f0-0000-7000-8001-000000000001";

    private sealed record PriceChange(Guid UnitId, int PlotNumber, decimal CurrentPrice, string Currency, int Changes);

    [Test]
    [AsStaff("admin")]
    public async Task Price_edits_are_listed_as_price_changes(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();

        using var first = await client.PutAsJsonAsync($"/v2/units/{Plot1}", new { price = 251_000m, description = "Corner plot." }, cancellationToken);
        using var second = await client.PutAsJsonAsync($"/v2/units/{Plot1}", new { price = 249_500m, description = "Corner plot." }, cancellationToken);
        using var sameAgain = await client.PutAsJsonAsync($"/v2/units/{Plot1}", new { price = 249_500m, description = "Corner plot, south facing." }, cancellationToken);
        var changes = await client.GetFromJsonAsync<PriceChange[]>($"/v2/developments/{Riverside}/price-changes", cancellationToken);

        await Assert.That(new[] { first.StatusCode, second.StatusCode, sameAgain.StatusCode }).All().Satisfy(s => s.IsEqualTo(HttpStatusCode.NoContent));
        await Assert.That(changes!.Select(c => (c.PlotNumber, c.CurrentPrice, c.Changes))).IsEquivalentTo([(1, 249_500m, 2)]);
    }

    [Test]
    [AsStaff("admin")]
    public async Task Price_edit_updates_the_sales_copy_in_the_same_request(CancellationToken cancellationToken)
    {
        // C5 Lab 5: Sales computes deposits from its own copy of the price (C3 Lab 1), so the edit must change both.
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();

        using var edit = await client.PutAsJsonAsync($"/v2/units/{Plot1}", new { price = 262_500m, description = "Corner plot." }, cancellationToken);

        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var read = new NpgsqlCommand("SELECT price_amount FROM sales.units WHERE id = @id", connection);
        read.Parameters.AddWithValue("id", Guid.Parse(Plot1));
        await Assert.That(edit.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
        await Assert.That((decimal)(await read.ExecuteScalarAsync(cancellationToken))!).IsEqualTo(262_500m);
    }
}