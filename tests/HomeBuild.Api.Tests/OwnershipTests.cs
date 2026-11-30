using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace HomeBuild.Api.Tests;

/// <summary>C4 Lab 4: BOLA. A buyer can't read another buyer's reservation, and can't tell that it exists.</summary>
public sealed class OwnershipTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Buyer_cannot_read_other_buyers_reservation_returns_404()
    {
        await using var api = await postgres.NewApiAsync();
        var buyerA = Guid.Parse(TestTokens.BuyerA);
        using var a = api.CreateClient();
        a.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", buyerA.ToString()));
        using var b = api.CreateClient();
        b.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.OtherBuyer));

        // Buyer A reserves for themselves (from step 3 on, a buyer may not name a buyer).
        using var created = await a.PostAsJsonAsync("/v1/units/0199a4f0-0000-7000-8001-000000000001/reservations",
            new { deposit = 1_000m, currency = "GBP" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var own = await a.GetAsync(created.Headers.Location, TestContext.Current.CancellationToken);
        using var other = await b.GetAsync(created.Headers.Location, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }
}
