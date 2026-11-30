using System.Net;
using System.Net.Http.Json;
using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 5 follow-up acceptance tests: keyset paging on v2 of a development's units.</summary>
public sealed class KeysetPagingTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Riverside = "0199a4f0-0000-7000-8000-000000000001";

    private sealed record Item(Guid Id, int PlotNumber);

    private sealed record Page(List<Item> Items, string? Next);

    private static async Task InsertUnitsAsync(string connectionString, int firstPlot, int count, Func<int, decimal> price)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        for (var i = 0; i < count; i++)
        {
            await using var insert = new NpgsqlCommand(
                "INSERT INTO catalogue.units (id, development_id, plot_number, price_amount, price_currency, name, description, tenant_id) VALUES (@id, @dev, @plot, @price, 'GBP', '', '', @tenant)", connection);
            insert.Parameters.AddWithValue("id", Guid.CreateVersion7());
            insert.Parameters.AddWithValue("dev", Guid.Parse(Riverside));
            insert.Parameters.AddWithValue("plot", firstPlot + i);
            insert.Parameters.AddWithValue("price", price(i));
            insert.Parameters.AddWithValue("tenant", HomeBuild.Api.Tenancy.Tenants.Demo);
            await insert.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Paging_returns_every_unit_exactly_once_while_rows_are_inserted()
    {
        await using var api = await postgres.NewApiAsync();
        var client = api.CreateClient();
        // 27 units in all; many share a price, so the id tie-breaker matters.
        await InsertUnitsAsync(api.ConnectionString, 100, 24, i => 200_000m + (i % 4) * 10_000m);
        var original = (await client.GetFromJsonAsync<Page>($"/v2/developments/{Riverside}/units?size=100", TestContext.Current.CancellationToken))!.Items.Select(i => i.Id).ToHashSet();
        Assert.Equal(27, original.Count);

        var seen = new List<Guid>();
        string? next = null;
        var pages = 0;
        do
        {
            var page = (await client.GetFromJsonAsync<Page>($"/v2/developments/{Riverside}/units?size=5" + (next is null ? "" : $"&after={next}"), TestContext.Current.CancellationToken))!;
            seen.AddRange(page.Items.Select(i => i.Id));
            next = page.Next;
            if (++pages == 1)
            {
                // Cheaper units land before the cursor: with offset paging they would push a seen unit onto the next page.
                await InsertUnitsAsync(api.ConnectionString, 200, 5, _ => 100_000m);
            }
        }
        while (next is not null);

        Assert.Equal(seen.Count, seen.Distinct().Count());
        Assert.Subset(seen.ToHashSet(), original);
    }

    [Fact]
    public async Task Cursor_is_opaque_and_tamper_evident()
    {
        await using var api = await postgres.NewApiAsync();
        var client = api.CreateClient();
        var first = (await client.GetFromJsonAsync<Page>($"/v2/developments/{Riverside}/units?size=1", TestContext.Current.CancellationToken))!;
        Assert.NotNull(first.Next);

        // Opaque: neither the price nor the id is readable in it.
        Assert.DoesNotContain(first.Items[0].Id.ToString(), first.Next, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("250000", first.Next, StringComparison.Ordinal);

        // Tamper-evident: change one character and the cursor is rejected.
        var tampered = first.Next[..^2] + (first.Next[^2] == 'A' ? 'B' : 'A') + first.Next[^1];
        var response = await client.GetAsync($"/v2/developments/{Riverside}/units?after={tampered}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var forged = await client.GetAsync($"/v2/developments/{Riverside}/units?after=250000|{first.Items[0].Id}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
    }
}
