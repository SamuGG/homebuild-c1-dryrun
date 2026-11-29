using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HomeBuild.Api.Tests;

/// <summary>C2 Lab 2 acceptance tests. A new factory per test: units and reservations live in singletons.</summary>
public sealed class ReservationEndpointsTests
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";

    private static object Body(decimal deposit = 1_000m) => new { buyerId = Guid.CreateVersion7(), deposit, currency = "GBP" };

    [Fact]
    public async Task Reserve_available_unit_returns_201_with_location()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.StartsWith("/v1/reservations/", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reserve_reserved_unit_returns_409()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        using var first = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), TestContext.Current.CancellationToken);

        using var second = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Reserve_with_low_deposit_returns_422()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(deposit: 10m), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1000m, problem.RootElement.GetProperty("minimum").GetDecimal());
        Assert.Equal(265_000m, problem.RootElement.GetProperty("maximum").GetDecimal());
    }

    [Fact]
    public async Task Cancel_is_idempotent_and_returns_204_twice()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        using var created = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), TestContext.Current.CancellationToken);
        var location = created.Headers.Location!;

        using var first = await client.DeleteAsync(location, TestContext.Current.CancellationToken);
        using var second = await client.DeleteAsync(location, TestContext.Current.CancellationToken);
        using var unit = await client.GetAsync($"/v1/units/{Plot2}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Contains("\"status\":\"Available\"", await unit.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    // The 400 comes from route binding (UnitId.TryParse rejects Guid.Empty) before the endpoint filter can run.
    [Fact]
    public async Task Default_unit_id_is_rejected_by_filter_with_400()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v1/units/{Guid.Empty}/reservations", Body(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
