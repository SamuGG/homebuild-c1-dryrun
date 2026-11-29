using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HomeBuild.Api.Tests;

/// <summary>C2 Lab 7. Test-server requests have no RemoteIpAddress, so they share one partition: a fresh factory per test.</summary>
public sealed class RateLimitTests
{
    private const string Reserve = "/v1/units/0199a4f0-0000-7000-8001-000000000002/reservations";

    private static async Task<HttpStatusCode[]> ReserveTimes(HttpClient client, int times)
    {
        var codes = new HttpStatusCode[times];
        for (var i = 0; i < times; i++)
        {
            using var response = await client.PostAsJsonAsync(Reserve, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, TestContext.Current.CancellationToken);
            codes[i] = response.StatusCode;
        }

        return codes;
    }

    [Fact]
    public async Task Eleventh_reservation_in_a_minute_returns_429()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        var codes = await ReserveTimes(client, 11);

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, codes[..10]);
        Assert.Equal(HttpStatusCode.TooManyRequests, codes[10]);
    }

    [Fact]
    public async Task Rejected_reservation_returns_429_with_Retry_After()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        await ReserveTimes(client, 10);

        using var rejected = await client.PostAsJsonAsync(Reserve, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.True(rejected.Headers.RetryAfter?.Delta > TimeSpan.Zero, $"Retry-After: {rejected.Headers.RetryAfter}");
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Reads_are_not_limited()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        await ReserveTimes(client, 11);

        for (var i = 0; i < 20; i++)
        {
            using var read = await client.GetAsync("/v1/units/0199a4f0-0000-7000-8001-000000000002", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }
    }
}
