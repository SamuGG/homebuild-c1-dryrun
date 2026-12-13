using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>Problem details for errors.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class ProblemDetailsTests(PostgresFixture postgres)
{
    private const string Plot2 = "/v1/units/0199a4f0-0000-7000-8001-000000000002/reservations";

    private static object Body(decimal deposit = 1_000m, string currency = "GBP") => new { buyerId = Guid.CreateVersion7(), deposit, currency };

    private static async Task<JsonElement> ProblemOf(HttpResponseMessage response)
    {
        await Assert.That(response.Content.Headers.ContentType?.MediaType).IsEqualTo("application/problem+json");
        return JsonElement.Parse(await response.Content.ReadAsStringAsync(TestContext.Current!.Execution.CancellationToken));
    }

    // A test-only endpoint that throws, inside the API's real pipeline (after its exception handler).
    private Task<ApiFactory> WithThrowingEndpoint() =>
        postgres.NewApiAsync(b => b.ConfigureServices(s => s.AddSingleton<IStartupFilter>(new ThrowingEndpoint())));

    private sealed class ThrowingEndpoint : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(e => e.MapGet("/test/throw", (HttpContext _) => throw new InvalidOperationException("secret detail: connection string xyz")));
        };
    }

    [Test]
    public async Task Invalid_reserve_request_returns_400_with_field_errors(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Plot2, Body(deposit: -1m, currency: "pounds"), cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        var errors = (await ProblemOf(response)).GetProperty("errors");
        await Assert.That(errors.TryGetProperty("Deposit", out _)).IsTrue();
        await Assert.That(errors.TryGetProperty("Currency", out _)).IsTrue();
    }

    [Test]
    public async Task Unit_unavailable_returns_problem_with_type_uri(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();
        using var first = await client.PostAsJsonAsync(Plot2, Body(), cancellationToken);

        using var second = await client.PostAsJsonAsync(Plot2, Body(), cancellationToken);

        await Assert.That(second.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That((await ProblemOf(second)).GetProperty("type").GetString()).IsEqualTo("https://homebuild.dev/problems/unit-unavailable");
    }

    [Test]
    public async Task Unhandled_exception_returns_500_problem_without_details(CancellationToken cancellationToken)
    {
        using var factory = await WithThrowingEndpoint();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/test/throw", cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.InternalServerError);
        var body = (await ProblemOf(response)).ToString();
        await Assert.That(body).DoesNotContain("secret detail");
        await Assert.That(body).DoesNotContain("InvalidOperationException");
    }

    [Test]
    public async Task Every_problem_has_traceId(CancellationToken cancellationToken)
    {
        using var factory = await WithThrowingEndpoint();
        using var client = factory.CreateClient();
        var ct = cancellationToken;

        using var invalid = await client.PostAsJsonAsync(Plot2, Body(deposit: -1m), ct);
        using var created = await client.PostAsJsonAsync(Plot2, Body(), ct);
        using var conflict = await client.PostAsJsonAsync(Plot2, Body(), ct);
        using var rejected = await client.PostAsJsonAsync("/v1/units/0199a4f0-0000-7000-8001-000000000003/reservations", Body(deposit: 10m), ct);
        using var notFound = await client.GetAsync("/no-such-route", ct);
        using var failed = await client.GetAsync("/test/throw", ct);
        using var emptyId = await client.PostAsJsonAsync($"/v1/units/{Guid.Empty}/reservations", Body(), ct);

        foreach (var response in new[] { invalid, conflict, rejected, notFound, failed, emptyId })
        {
            var problem = await ProblemOf(response);
            await Assert.That(problem.TryGetProperty("traceId", out var traceId) && traceId.GetString() is { Length: > 0 }).IsTrue().Because($"{(int)response.StatusCode}: {problem}");
        }

        await Assert.That(emptyId.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
    }
}