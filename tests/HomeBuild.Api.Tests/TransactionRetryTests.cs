using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HomeBuild.Payments.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Payments;
using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C8 Lab 4: the execution strategy retries whole units of work, and only those.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class TransactionRetryTests(PostgresFixture postgres)
{
    private static async Task<object?> SqlAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    [Test]
    public async Task User_transaction_without_strategy_fails_fast(CancellationToken cancellationToken)
    {
        var database = await postgres.NewDatabaseAsync();
        await using var db = new PaymentsDbContext(new DbContextOptionsBuilder<PaymentsDbContext>()
            .UseNpgsql(database, o => o.EnableRetryOnFailure()).UseSnakeCaseNamingConvention().Options);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken); // succeeds
        // ExecuteSqlRaw doesn't go through the strategy and runs inside the transaction; a query does, and throws.
        await Assert.That(await db.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken)).IsEqualTo(-1);
        var error = await Assert.That(() => db.Database.SqlQueryRaw<int>("SELECT 1 AS \"Value\"").ToListAsync(cancellationToken)).ThrowsExactly<InvalidOperationException>();

        Console.WriteLine($"FAILFAST {error!.Message}");
        await Assert.That(error.Message).Contains("does not support user-initiated transactions");
    }

    [Test]
    public async Task Transient_failure_retries_whole_unit_of_work(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync(b => b.ConfigureAppConfiguration(c =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:WebhookSecret"] = StripeWebhooks.Secret })));
        // A real transient error at the first commit: a deferred trigger raises 40001 (serialization_failure) once.
        // The sequence counts commits; nextval isn't rolled back with the transaction.
        await SqlAsync(api.ConnectionString, """
            CREATE SEQUENCE payments.commit_attempts;
            CREATE FUNCTION payments.fail_first_commit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF nextval('payments.commit_attempts') = 1 THEN
                RAISE EXCEPTION 'injected serialization failure at commit' USING ERRCODE = '40001';
              END IF;
              RETURN NULL;
            END $$;
            CREATE CONSTRAINT TRIGGER fail_first_commit AFTER INSERT ON payments.deposits
              DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION payments.fail_first_commit();
            GRANT USAGE ON SEQUENCE payments.commit_attempts TO homebuild_app;
            """, cancellationToken);
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer"));
        using var created = await buyer.PostAsJsonAsync("/v2/units/0199a4f0-0000-7000-8001-000000000002/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        var reservation = JsonElement.Parse(await created.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();
        using var stripe = api.CreateClient();
        stripe.DefaultRequestHeaders.Authorization = null;
        var payload = StripeWebhooks.SessionEvent("evt_retry", "checkout.session.completed", "cs_test_retry", reservation, HomeBuild.Api.Tenancy.Tenants.Demo);

        using var request = StripeWebhooks.Request(payload, StripeWebhooks.Sign(payload));
        using var response = await stripe.SendAsync(request, cancellationToken);

        var attempts = await SqlAsync(api.ConnectionString, "SELECT last_value FROM payments.commit_attempts", cancellationToken);
        var state = await SqlAsync(api.ConnectionString, $"SELECT split_part(state, '|', 1) FROM sales.reservations WHERE id = '{reservation}'", cancellationToken);
        var rows = await SqlAsync(api.ConnectionString, "SELECT (SELECT count(*) FROM payments.deposits)||'/'||(SELECT count(*) FROM payments.processed_webhook_events)", cancellationToken);
        Console.WriteLine($"RETRY status={(int)response.StatusCode} commits={attempts} state={state} deposits/events={rows}");
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(attempts).IsEqualTo(2L);
        await Assert.That(state).IsEqualTo("Confirmed");
        await Assert.That(rows).IsEqualTo("1/1");
    }

    [Test]
    public async Task No_stripe_call_inside_transaction(CancellationToken cancellationToken)
    {
        var stripe = new StubStripe();
        using var api = await postgres.NewApiAsync(stripe.Install);
        await using var scope = api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = Tenants.Demo;
        var sales = scope.ServiceProvider.GetRequiredService<HomeBuild.Api.Modules.Sales.SalesDbContext>();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();
        var request = new CheckoutSessionRequest(ReservationId.New(), Tenants.Demo, new UnitId(Guid.CreateVersion7()), 100_000, "GBP", "Deposit",
            new Uri("https://web.test/paid"), new Uri("https://web.test/cancelled"), DateTimeOffset.UtcNow.AddHours(2));

        // Any module's transaction counts: here Sales', seen by the Payments adapter through the interceptor.
        Exception? inside = null;
        await sales.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            await using var transaction = await sales.Database.BeginTransactionAsync(ct);
            inside = await Assert.That(() => gateway.CreateCheckoutSessionAsync(request, ct)).ThrowsExactly<InvalidOperationException>();
            await transaction.CommitAsync(ct);
        }, cancellationToken);
        var outside = await gateway.CreateCheckoutSessionAsync(request, cancellationToken); // after the commit: allowed

        Console.WriteLine($"GUARD inside: {inside!.Message} | outside: {outside.Id} | stripe requests: {stripe.Requests.Count}");
        await Assert.That(stripe.Requests.Count).IsEqualTo(1);
    }
}
