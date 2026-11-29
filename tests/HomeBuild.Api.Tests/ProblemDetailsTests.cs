using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>C2 Lab 4 acceptance tests.</summary>
public sealed class ProblemDetailsTests
{
    private const string Plot2 = "/v1/units/0199a4f0-0000-7000-8001-000000000002/reservations";

    private static object Body(decimal deposit = 1_000m, string currency = "GBP") => new { buyerId = Guid.CreateVersion7(), deposit, currency };

    private static async Task<JsonElement> ProblemOf(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // The test host adds one endpoint that throws, inside the API's real pipeline (after its exception handler).
    private static WebApplicationFactory<Program> WithThrowingEndpoint() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureServices(s =>
            s.AddSingleton<IStartupFilter>(new ThrowingEndpoint())));

    private sealed class ThrowingEndpoint : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(e => e.MapGet("/test/throw", (HttpContext _) => throw new InvalidOperationException("secret detail: connection string xyz")));
        };
    }

    [Fact]
    public async Task Invalid_reserve_request_returns_400_with_field_errors()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Plot2, Body(deposit: -1m, currency: "pounds"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await ProblemOf(response)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("Deposit", out _));
        Assert.True(errors.TryGetProperty("Currency", out _));
    }

    [Fact]
    public async Task Unit_unavailable_returns_problem_with_type_uri()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        using var first = await client.PostAsJsonAsync(Plot2, Body(), TestContext.Current.CancellationToken);

        using var second = await client.PostAsJsonAsync(Plot2, Body(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("https://homebuild.dev/problems/unit-unavailable", (await ProblemOf(second)).GetProperty("type").GetString());
    }

    [Fact]
    public async Task Unhandled_exception_returns_500_problem_without_details()
    {
        using var factory = WithThrowingEndpoint();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/test/throw", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("secret detail", body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_problem_has_traceId()
    {
        using var factory = WithThrowingEndpoint();
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var invalid = await client.PostAsJsonAsync(Plot2, Body(deposit: -1m), ct);
        using var created = await client.PostAsJsonAsync(Plot2, Body(), ct);
        using var conflict = await client.PostAsJsonAsync(Plot2, Body(), ct);
        using var rejected = await client.PostAsJsonAsync("/v1/units/0199a4f0-0000-7000-8001-000000000003/reservations", Body(deposit: 10m), ct);
        using var notFound = await client.GetAsync("/no-such-route", ct);
        using var failed = await client.GetAsync("/test/throw", ct);
        using var badPage = await client.GetAsync("/v1/developments?page=0", ct);

        foreach (var response in new[] { invalid, conflict, rejected, notFound, failed, badPage })
        {
            var problem = await ProblemOf(response);
            Assert.True(problem.TryGetProperty("traceId", out var traceId) && traceId.GetString() is { Length: > 0 },
                $"{(int)response.StatusCode} has no traceId: {problem}");
        }
    }
}
