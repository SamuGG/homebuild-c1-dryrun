using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Domain;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C8 Lab 3: Idempotency-Key on reservation and payment POSTs.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class IdempotencyTests(PostgresFixture postgres)
{
    private const string Plot2 = "/v2/units/0199a4f0-0000-7000-8001-000000000002/reservations";

    private static HttpRequestMessage Reserve(Guid? key, decimal deposit = 1_000m, string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Plot2) { Content = JsonContent.Create(new { deposit, currency = "GBP" }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? TestTokens.Access("buyer"));
        if (key is { } k)
        {
            request.Headers.Add("Idempotency-Key", k.ToString());
        }

        return request;
    }

    [Test]
    public async Task Same_key_same_body_replays_response(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        var key = Guid.CreateVersion7();

        using var first = await client.SendAsync(Reserve(key), cancellationToken);
        using var second = await client.SendAsync(Reserve(key), cancellationToken);

        await Assert.That(first.StatusCode).IsEqualTo(HttpStatusCode.Created);
        await Assert.That(second.StatusCode).IsEqualTo(HttpStatusCode.Created);
        var a = JsonElement.Parse(await first.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();
        var b = JsonElement.Parse(await second.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();
        await Assert.That(b).IsEqualTo(a);
        await Assert.That(second.Headers.Location).IsEqualTo(first.Headers.Location);
    }

    private static async Task<long> StoredKeysAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM idempotency.idempotency_keys", connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    [Test]
    public async Task Same_key_different_body_returns_422(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        var key = Guid.CreateVersion7();

        using var first = await client.SendAsync(Reserve(key, 1_000m), cancellationToken);
        using var second = await client.SendAsync(Reserve(key, 2_000m), cancellationToken);

        await Assert.That(first.StatusCode).IsEqualTo(HttpStatusCode.Created);
        await Assert.That(second.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
    }

    [Test]
    public async Task Missing_key_returns_400(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        using var request = Reserve(null);
        request.Options.Set(IdempotencyKeys.Omit, true);

        using var response = await client.SendAsync(request, cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(await response.Content.ReadAsStringAsync(cancellationToken)).Contains("Idempotency-Key");
    }

    [Test]
    public async Task Answers_before_the_endpoint_are_not_stored(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        var key = Guid.CreateVersion7();

        // No membership: the tenant check answers 403 before the middleware; a site manager: authorisation answers 403.
        using var noTenant = await client.SendAsync(Reserve(key, token: TestTokens.Access("buyer", Guid.NewGuid().ToString())), cancellationToken);
        using var wrongRole = await client.SendAsync(Reserve(key, token: TestTokens.Access("site-manager")), cancellationToken);
        using var anonymous = await client.SendAsync(Reserve(key, token: "not-a-token"), cancellationToken);

        await Assert.That(noTenant.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await Assert.That(wrongRole.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await Assert.That(anonymous.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await Assert.That(await StoredKeysAsync(api.ConnectionString, cancellationToken)).IsEqualTo(0L);
    }

    /// <summary>Holds the first request inside the endpoint until released, so the second arrives while the key is in progress.</summary>
    private sealed class SlowCatalogue(ICatalogueQueries inner, TaskCompletionSource entered, TaskCompletionSource release) : ICatalogueQueries
    {
        public async Task<string> FindDepositStrategyAsync(DevelopmentId id, CancellationToken cancellationToken)
        {
            entered.TrySetResult(); // the key is claimed and the endpoint is running
            await release.Task.WaitAsync(cancellationToken); // a signal, not a sleep (C8 Lab 3)
            return await inner.FindDepositStrategyAsync(id, cancellationToken);
        }

        public Task<string> FindStageScheduleAsync(DevelopmentId id, CancellationToken cancellationToken) => inner.FindStageScheduleAsync(id, cancellationToken);

        public Task<UnitPriceAndSchedule?> FindPriceAndScheduleAsync(UnitId unitId, CancellationToken cancellationToken) => inner.FindPriceAndScheduleAsync(unitId, cancellationToken);
    }

    [Test]
    public async Task Concurrent_same_key_returns_409_for_second(CancellationToken cancellationToken)
    {
        // Two API instances over one database, as C3 Lab 3: the claim must live in the database, not in either process.
        var database = await postgres.NewDatabaseAsync();
        var app = await postgres.AppConnectionStringAsync(database);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var slow = new ApiFactory(database, app, b => b.ConfigureTestServices(services =>
        {
            var real = services.Single(d => d.ServiceType == typeof(ICatalogueQueries));
            services.Remove(real);
            services.AddScoped<ICatalogueQueries>(sp => new SlowCatalogue((ICatalogueQueries)ActivatorUtilities.CreateInstance(sp, real.ImplementationType!), entered, release));
        }));
        using var fast = new ApiFactory(database, app);
        using var a = slow.CreateClient();
        using var b = fast.CreateClient();
        var key = Guid.CreateVersion7();

        var first = a.SendAsync(Reserve(key), cancellationToken);
        await entered.Task.WaitAsync(cancellationToken); // A has claimed the key and is inside the endpoint
        using var second = await b.SendAsync(Reserve(key), cancellationToken);
        release.SetResult(); // only now may A finish
        using var firstResponse = await first;
        using var retry = await b.SendAsync(Reserve(key), cancellationToken);

        Console.WriteLine($"CONCURRENT first={(int)firstResponse.StatusCode} second={(int)second.StatusCode} retry={(int)retry.StatusCode}");
        await Assert.That(firstResponse.StatusCode).IsEqualTo(HttpStatusCode.Created);
        await Assert.That(second.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(retry.StatusCode).IsEqualTo(HttpStatusCode.Created); // after the first finishes: replayed
    }

    [Test]
    public async Task Key_is_scoped_to_the_caller(CancellationToken cancellationToken)
    {
        // The Break, kept as a test: another buyer reusing a key gets their own outcome, never the first buyer's response.
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        var key = Guid.CreateVersion7();

        using var a = await client.SendAsync(Reserve(key, token: TestTokens.Access("buyer", TestTokens.BuyerA)), cancellationToken);
        using var b = await client.SendAsync(Reserve(key, token: TestTokens.Access("buyer", TestTokens.OtherBuyer)), cancellationToken);

        await Assert.That(a.StatusCode).IsEqualTo(HttpStatusCode.Created);
        await Assert.That(b.StatusCode).IsEqualTo(HttpStatusCode.Conflict); // the unit is taken: B's own answer
        await Assert.That(b.Headers.Contains("Idempotent-Replayed")).IsFalse();
    }
}