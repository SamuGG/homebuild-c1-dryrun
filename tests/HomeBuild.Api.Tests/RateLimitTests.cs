using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc.Testing;

namespace HomeBuild.Api.Tests;

/// <summary>Rate limiting. Anonymous test-server requests have no RemoteIpAddress, so they share one partition; signed-in callers get one each. A fresh factory per test.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class RateLimitTests(PostgresFixture postgres)
{
    private const string Reserve = "/v1/units/0199a4f0-0000-7000-8001-000000000002/reservations";

    private static async Task<HttpStatusCode[]> ReserveTimes(HttpClient client, int times)
    {
        var codes = new HttpStatusCode[times];
        for (var i = 0; i < times; i++)
        {
            using var response = await client.PostAsJsonAsync(Reserve, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, TestContext.Current!.Execution.CancellationToken);
            codes[i] = response.StatusCode;
        }

        return codes;
    }

    [Test]
    public async Task Eleventh_reservation_in_a_minute_returns_429()
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        var codes = await ReserveTimes(client, 11);

        await Assert.That(codes[..10]).DoesNotContain(HttpStatusCode.TooManyRequests);
        await Assert.That(codes[10]).IsEqualTo(HttpStatusCode.TooManyRequests);
    }

    [Test]
    public async Task Rejected_reservation_returns_429_with_Retry_After(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();
        await ReserveTimes(client, 10);

        using var rejected = await client.PostAsJsonAsync(Reserve, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, cancellationToken);

        await Assert.That(rejected.StatusCode).IsEqualTo(HttpStatusCode.TooManyRequests);
        await Assert.That(rejected.Headers.RetryAfter?.Delta > TimeSpan.Zero).IsTrue();
        await Assert.That(rejected.Content.Headers.ContentType?.MediaType).IsEqualTo("application/problem+json");
    }

    [Test]
    public async Task Each_buyer_has_their_own_limit(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var first = factory.CreateClient();
        first.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Access("buyer"));
        using var second = factory.CreateClient();
        second.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Access("buyer", TestTokens.OtherBuyer));

        var codes = await ReserveTimes(first, 11);
        using var other = await second.PostAsJsonAsync(Reserve, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, cancellationToken);

        await Assert.That(codes[10]).IsEqualTo(HttpStatusCode.TooManyRequests);
        await Assert.That(other.StatusCode).IsNotEqualTo(HttpStatusCode.TooManyRequests);
    }

    [Test]
    public async Task Reads_are_not_limited(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();
        await ReserveTimes(client, 11);

        for (var i = 0; i < 20; i++)
        {
            using var read = await client.GetAsync("/v1/units/0199a4f0-0000-7000-8001-000000000002", cancellationToken);
            await Assert.That(read.StatusCode).IsEqualTo(HttpStatusCode.OK);
        }
    }
}