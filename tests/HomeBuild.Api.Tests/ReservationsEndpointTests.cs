using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HomeBuild.Api.Tests;

public sealed class ReservationsEndpointTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task Second_reservation_of_same_unit_returns_409()
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();
        var url = "/v1/units/0199a4f0-0000-7000-8001-000000000001/reservations";
        var request = new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" };

        using var first = await client.PostAsJsonAsync(url, request, TestContext.Current.CancellationToken);
        using var second = await client.PostAsJsonAsync(url, request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }
}
