using System.Diagnostics;
using System.Net;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C11 Lab 5: liveness says the process can respond; readiness says it can do useful work now. Probes are anonymous, so
/// every client here drops the factory's default token: with a token, C4's claims transformation would query memberships
/// and the probe would fail for a reason that has nothing to do with health.
/// </summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class HealthTests(PostgresFixture fixture)
{
    // Nothing listens on port 1: connections are refused at once.
    private const string Nowhere = "Host=127.0.0.1;Port=1;Database=homebuild;Username=homebuild_app;Password=unused;Timeout=1";

    // A non-routable address: a connection attempt hangs until its own timeout (Npgsql's, 15 s here).
    private const string BlackHole = "Host=10.255.255.1;Port=5432;Database=homebuild;Username=homebuild_app;Password=unused;Timeout=15";

    private static ApiFactory Api(string connectionString) => new(connectionString, connectionString, b => b
        .UseSetting("Health:Delay", "00:00:00")
        .UseSetting("Health:Period", "00:00:01"));

    private static HttpClient AnonymousClient(ApiFactory api)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;
        return client;
    }

    /// <summary>The first readiness report, published on the schedule (not run by the probe).</summary>
    private static async Task<HealthReportSeen> FirstReportAsync(ApiFactory api)
    {
        var readiness = api.Services.GetRequiredService<ReadinessCache>();
        var clock = Stopwatch.StartNew();
        while (readiness.Latest is null && clock.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(50);
        }

        return new(readiness.Latest is not null, clock.Elapsed);
    }

    private sealed record HealthReportSeen(bool Published, TimeSpan After);

    [Test]
    public async Task Ready_is_unhealthy_when_database_down_but_alive_is_healthy()
    {
        await using var api = Api(Nowhere);
        using var client = AnonymousClient(api);

        await Assert.That((await client.GetAsync("/alive")).StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That((await FirstReportAsync(api)).Published).IsTrue();

        var ready = await client.GetAsync("/ready");
        await Assert.That(ready.StatusCode).IsEqualTo(HttpStatusCode.ServiceUnavailable);
        await Assert.That(await ready.Content.ReadAsStringAsync()).Contains("\"database\":\"Unhealthy\"");
        // Liveness still answers with the database down: a restart wouldn't bring it back.
        await Assert.That((await client.GetAsync("/alive")).StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async Task Ready_is_healthy_when_database_is_migrated()
    {
        // As the app role, like the AppHost and production: it must be able to read every schema's migration history
        // (the first AppHost run was Unhealthy with "42501: permission denied for table __ef_migrations_history").
        var connectionString = await fixture.NewDatabaseAsync();
        await using var api = Api(await fixture.AppConnectionStringAsync(connectionString));
        using var client = AnonymousClient(api);

        await Assert.That((await FirstReportAsync(api)).Published).IsTrue();
        var ready = await client.GetAsync("/ready");
        await Assert.That(await ready.Content.ReadAsStringAsync()).Contains("\"database\":\"Healthy\"");
        await Assert.That(ready.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async Task Health_check_with_slow_dependency_times_out_quickly()
    {
        await using var api = Api(BlackHole);
        using var client = AnonymousClient(api);

        // The database doesn't answer for 15 s; the check gives up at its own timeout (2 s), so the first report comes
        // well before the connection attempt would have.
        var seen = await FirstReportAsync(api);
        await Assert.That(seen.Published).IsTrue();
        await Assert.That(seen.After).IsLessThan(ReadinessExtensions.DefaultTimeout + TimeSpan.FromSeconds(2));

        var ready = await client.GetAsync("/ready");
        await Assert.That(ready.StatusCode).IsEqualTo(HttpStatusCode.ServiceUnavailable);
    }
}