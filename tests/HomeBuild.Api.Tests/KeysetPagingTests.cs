using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.DataProtection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 5 follow-up acceptance tests: keyset paging on v2 of a development's units.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class KeysetPagingTests(PostgresFixture postgres)
{
    private const string Riverside = "0199a4f0-0000-7000-8000-000000000001";

    private sealed record Item(Guid Id, int PlotNumber);

    private sealed record Page(List<Item> Items, string? Next);

    private static async Task InsertUnitsAsync(string connectionString, int firstPlot, int count, Func<int, decimal> price)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current!.Execution.CancellationToken);
        for (var i = 0; i < count; i++)
        {
            await using var insert = new NpgsqlCommand(
                "INSERT INTO catalogue.units (id, development_id, plot_number, price_amount, price_currency, name, description, tenant_id) VALUES (@id, @dev, @plot, @price, 'GBP', '', '', @tenant)", connection);
            insert.Parameters.AddWithValue("id", Guid.CreateVersion7());
            insert.Parameters.AddWithValue("dev", Guid.Parse(Riverside));
            insert.Parameters.AddWithValue("plot", firstPlot + i);
            insert.Parameters.AddWithValue("price", price(i));
            insert.Parameters.AddWithValue("tenant", HomeBuild.Api.Tenancy.Tenants.Demo);
            await insert.ExecuteNonQueryAsync(TestContext.Current!.Execution.CancellationToken);
        }
    }

    [Test]
    public async Task Paging_returns_every_unit_exactly_once_while_rows_are_inserted(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        var client = api.CreateClient();
        // 27 units in all; many share a price, so the id tie-breaker matters.
        await InsertUnitsAsync(api.ConnectionString, 100, 24, i => 200_000m + (i % 4) * 10_000m);
        var original = (await client.GetFromJsonAsync<Page>($"/v2/developments/{Riverside}/units?size=100", cancellationToken))!.Items.Select(i => i.Id).ToHashSet();
        await Assert.That(original.Count).IsEqualTo(27);

        var seen = new List<Guid>();
        string? next = null;
        var pages = 0;
        do
        {
            var page = (await client.GetFromJsonAsync<Page>($"/v2/developments/{Riverside}/units?size=5" + (next is null ? "" : $"&after={next}"), cancellationToken))!;
            seen.AddRange(page.Items.Select(i => i.Id));
            next = page.Next;
            if (++pages == 1)
            {
                // Cheaper units land before the cursor: with offset paging they would push a seen unit onto the next page.
                await InsertUnitsAsync(api.ConnectionString, 200, 5, _ => 100_000m);
            }
        }
        while (next is not null);

        await Assert.That(seen.Distinct().Count()).IsEqualTo(seen.Count);
        await Assert.That(original).IsSubsetOf(seen.ToHashSet());
    }

    [Test]
    public async Task Cursor_is_opaque_and_tamper_evident(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        var client = api.CreateClient();
        var first = (await client.GetFromJsonAsync<Page>($"/v2/developments/{Riverside}/units?size=1", cancellationToken))!;
        await Assert.That(first.Next).IsNotNull();

        // Opaque: neither the price nor the id is readable in it.
        await Assert.That(first.Next).DoesNotContain(first.Items[0].Id.ToString());
        await Assert.That(first.Next).DoesNotContain("250000");

        // Tamper-evident: change one character and the cursor is rejected.
        var tampered = first.Next[..^2] + (first.Next[^2] == 'A' ? 'B' : 'A') + first.Next[^1];
        var response = await client.GetAsync($"/v2/developments/{Riverside}/units?after={tampered}", cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);

        var forged = await client.GetAsync($"/v2/developments/{Riverside}/units?after=250000|{first.Items[0].Id}", cancellationToken);
        await Assert.That(forged.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task Stale_cursor_returns_400(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        var client = api.CreateClient();
        var first = (await client.GetFromJsonAsync<Page>($"/v2/developments/{Riverside}/units?size=1", cancellationToken))!;

        // A well-formed cursor protected by another key ring, as after a restart that created new keys locally.
        var otherKeys = new EphemeralDataProtectionProvider().CreateProtector("HomeBuild.Catalogue.UnitsCursor.v1");
        var stale = otherKeys.Protect($"250000|{first.Items[0].Id}");
        var response = await client.GetAsync($"/v2/developments/{Riverside}/units?after={Uri.EscapeDataString(stale)}", cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(response.Content.Headers.ContentType?.MediaType).IsEqualTo("application/problem+json");
    }
}