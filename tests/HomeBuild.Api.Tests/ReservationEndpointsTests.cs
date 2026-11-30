using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HomeBuild.Api.Tests;

/// <summary>C2 Lab 2 acceptance tests. A new factory per test: units and reservations live in singletons.</summary>
public sealed class ReservationEndpointsTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";

    private static object Body(decimal deposit = 1_000m) => new { buyerId = Guid.CreateVersion7(), deposit, currency = "GBP" };

    [Fact]
    public async Task Reserve_available_unit_returns_201_with_location()
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.StartsWith("/v1/reservations/", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reserve_reserved_unit_returns_409()
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();
        using var first = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), TestContext.Current.CancellationToken);

        using var second = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Reserve_with_low_deposit_returns_422()
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(deposit: 10m), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = JsonElement.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1000m, problem.GetProperty("minimum").GetDecimal());
        Assert.Equal(265_000m, problem.GetProperty("maximum").GetDecimal());
    }

    [Fact]
    public async Task Cancel_is_idempotent_and_returns_204_twice()
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();
        using var created = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), TestContext.Current.CancellationToken);

        using var first = await client.DeleteAsync(created.Headers.Location, TestContext.Current.CancellationToken);
        using var second = await client.DeleteAsync(created.Headers.Location, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
    }

    [Fact]
    public async Task Default_unit_id_is_rejected_with_400()
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v1/units/{Guid.Empty}/reservations", Body(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
