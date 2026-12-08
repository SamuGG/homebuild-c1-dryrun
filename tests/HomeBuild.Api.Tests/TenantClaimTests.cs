using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

using HomeBuild.Api.Tenancy;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C4 Lab 5 acceptance tests: a signed-in user's tenant comes from their membership, never from the client.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class TenantClaimTests(PostgresFixture postgres)
{
    internal static readonly Guid TenantB = Guid.Parse("0199a4f0-0000-7000-8004-0000000000bb");
    internal static readonly Guid DevelopmentB = Guid.Parse("0199a4f0-0000-7000-8000-0000000000bb");
    internal static readonly Guid UnitB = Guid.Parse("0199a4f0-0000-7000-8001-0000000000bb");

    private sealed record DevelopmentItem(Guid Id, string Name);

    private sealed record DevelopmentPage(List<DevelopmentItem> Items, int Total);

    // Tenant B's development and unit, written as the owner (a superuser in the container, so RLS doesn't stop it).
    internal static async Task AddTenantBAsync(string ownerConnection)
    {
        await using var connection = new NpgsqlConnection(ownerConnection);
        await connection.OpenAsync(TestContext.Current!.Execution.CancellationToken);
        await using var insert = new NpgsqlCommand("""
            INSERT INTO catalogue.developments (id, name, deposit_strategy, tenant_id) VALUES (@dev, 'Tenant B Heights', 'fixed', @tenant);
            INSERT INTO catalogue.units (id, development_id, plot_number, price_amount, price_currency, name, description, tenant_id)
            VALUES (@unit, @dev, 1, 300000, 'GBP', 'Plot 1, Tenant B Heights', 'A home with a balcony.', @tenant);
            INSERT INTO sales.units (id, development_id, plot_number, status, price_amount, price_currency, tenant_id)
            VALUES (@unit, @dev, 1, 'Available', 300000, 'GBP', @tenant);
            """, connection);
        insert.Parameters.AddWithValue("dev", DevelopmentB);
        insert.Parameters.AddWithValue("unit", UnitB);
        insert.Parameters.AddWithValue("tenant", TenantB);
        await insert.ExecuteNonQueryAsync(TestContext.Current!.Execution.CancellationToken);
    }

    [Test]
    public async Task Header_tenant_is_ignored(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        await AddTenantBAsync(api.ConnectionString);
        using var client = api.CreateClient();
        // A tenant A (demo) buyer forges tenant B's header.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.BuyerA));
        client.DefaultRequestHeaders.Remove("X-Tenant-Id");
        client.DefaultRequestHeaders.Add("X-Tenant-Id", TenantB.ToString());

        var page = await client.GetFromJsonAsync<DevelopmentPage>("/v1/developments", cancellationToken);

        await Assert.That(page!.Items).DoesNotContain(d => d.Id == DevelopmentB);
        await Assert.That(page.Items).Contains(d => d.Name == "Riverside Gardens");
    }

    [Test]
    public async Task User_without_membership_gets_403(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", Guid.NewGuid().ToString()));

        using var tenantRead = await client.GetAsync("/v1/developments", cancellationToken);
        using var me = await client.GetAsync("/me", cancellationToken);

        await Assert.That(tenantRead.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await Assert.That(tenantRead.Content.Headers.ContentType?.MediaType).IsEqualTo("application/problem+json");
        await Assert.That(me.StatusCode).IsEqualTo(HttpStatusCode.OK); // /me isn't tenant data
    }

    [Test]
    public async Task Tenant_A_buyer_token_cannot_reach_tenant_B_data(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        await AddTenantBAsync(api.ConnectionString);
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.BuyerA));
        client.DefaultRequestHeaders.Remove("X-Tenant-Id");
        client.DefaultRequestHeaders.Add("X-Tenant-Id", TenantB.ToString());
        var ct = cancellationToken;

        // Through the API: B's unit is invisible, B's development page too, and it can't be reserved.
        using var unit = await client.GetAsync($"/v1/units/{UnitB}", ct);
        using var page = await client.GetAsync($"/v1/developments/{DevelopmentB}/page", ct);
        using var reserve = await client.PostAsJsonAsync($"/v1/units/{UnitB}/reservations", new { deposit = 1_000m, currency = "GBP" }, ct);
        await Assert.That(unit.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        // C3's page answers an unknown development with an empty list, so B's page is empty rather than 404.
        await Assert.That(await page.Content.ReadAsStringAsync(ct)).IsEqualTo("[]");
        await Assert.That(reserve.StatusCode).IsEqualTo(HttpStatusCode.NotFound);

        // Through RLS: as the app role with the claim's tenant set, raw SQL sees only tenant A's rows.
        await using var connection = new NpgsqlConnection(api.AppConnectionString);
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var set = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{Tenants.Demo}', true)", connection, tx);
        await set.ExecuteNonQueryAsync(ct);
        await using var count = new NpgsqlCommand("SELECT count(*) FROM catalogue.units WHERE id = @unit", connection, tx);
        count.Parameters.AddWithValue("unit", UnitB);
        await Assert.That((long)(await count.ExecuteScalarAsync(ct))!).IsEqualTo(0L);
    }
}