using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;

namespace HomeBuild.Api.Tests;

/// <summary>C2 Lab 2 acceptance tests. A new factory per test: units and reservations live in singletons.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class ReservationEndpointsTests(PostgresFixture postgres)
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";

    private static object Body(decimal deposit = 1_000m) => new { buyerId = Guid.CreateVersion7(), deposit, currency = "GBP" };

    [Test]
    public async Task Reserve_available_unit_returns_201_with_location(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Created);
        await Assert.That(response.Headers.Location?.OriginalString).StartsWith("/v1/reservations/");
    }

    [Test]
    public async Task Reserve_reserved_unit_returns_409(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();
        using var first = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), cancellationToken);

        using var second = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), cancellationToken);

        await Assert.That(second.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    [Test]
    public async Task Reserve_with_low_deposit_returns_422(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(deposit: 10m), cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
        var problem = JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        await Assert.That(problem.GetProperty("minimum").GetDecimal()).IsEqualTo(1000m);
        await Assert.That(problem.GetProperty("maximum").GetDecimal()).IsEqualTo(265_000m);
    }

    [Test]
    public async Task Cancel_is_idempotent_and_returns_204_twice(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();
        using var created = await client.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", Body(), cancellationToken);

        using var first = await client.DeleteAsync(created.Headers.Location, cancellationToken);
        using var second = await client.DeleteAsync(created.Headers.Location, cancellationToken);

        await Assert.That(first.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
        await Assert.That(second.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
    }

    [Test]
    public async Task Default_unit_id_is_rejected_with_400(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v1/units/{Guid.Empty}/reservations", Body(), cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }
}