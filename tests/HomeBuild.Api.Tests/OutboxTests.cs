using System.Collections.Concurrent;
using System.Net;

using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>The transactional outbox and its relay, on the in-memory bus (CI has no AWS).</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class OutboxTests(PostgresFixture postgres)
{
    private const string Plot2 = MilestoneEventTests.Plot2;

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Event_and_change_commit_together_or_not_at_all(bool commit, CancellationToken cancellationToken)
    {
        // The relay stays off (the test hosts' default) so the row is still unpublished when we look.
        using var api = await postgres.NewApiAsync();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = Tenants.Demo;
            var db = scope.ServiceProvider.GetRequiredService<ConstructionDbContext>();
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var progress = await db.BuildProgress.SingleAsync(b => b.UnitId == new UnitId(Guid.Parse(Plot2)), ct);
                await Assert.That(progress.Complete(Milestone.Roof, TestTokens.SiteManagerA, DateTimeOffset.UtcNow).Value).IsTypeOf<MilestoneChanged>();
                await db.SaveChangesAsync(ct);
                if (commit)
                {
                    await transaction.CommitAsync(ct);
                }
                else
                {
                    await transaction.RollbackAsync(ct);
                }
            }, cancellationToken);
        }

        var status = await ScalarAsync<string>(api.ConnectionString, $"SELECT milestones->2->>'Status' FROM construction.build_progress WHERE unit_id = '{Plot2}'", cancellationToken);
        var rows = await ScalarAsync<long>(api.ConnectionString, "SELECT count(*) FROM construction.outbox_messages WHERE type = 'MilestoneCompleted'", cancellationToken);
        await Assert.That((status, rows)).IsEqualTo(commit ? ("Completed", 1L) : ("InProgress", 0L));
    }

    [Test]
    public async Task Two_relays_do_not_publish_the_same_row_concurrently(CancellationToken cancellationToken)
    {
        var publisher = new RecordingPublisher { Delay = TimeSpan.FromMilliseconds(2) };
        using var api = await postgres.NewApiAsync(web => web.ConfigureTestServices(s => s.AddSingleton<IMessagePublisher>(publisher)));
        var ids = await InsertOutboxRowsAsync(api.ConnectionString, 300, cancellationToken);
        var relay = api.Services.GetRequiredService<OutboxRelay<ConstructionDbContext>>();

        // Two relays drain the outbox at once, each batch its own transaction and connection.
        async Task<int> DrainAsync()
        {
            var batches = 0;
            while (await relay.PublishBatchAsync(cancellationToken) > 0)
            {
                batches++;
            }

            return batches;
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var batches = await Task.WhenAll(DrainAsync(), DrainAsync());
        // The Break step's numbers: with SKIP LOCKED both relays publish batches side by side.
        Console.WriteLine($"Two relays: 300 rows in {clock.ElapsedMilliseconds} ms; batches {batches[0]} + {batches[1]}");

        await Assert.That(publisher.Published.Count).IsEqualTo(300);
        await Assert.That(publisher.Published.Distinct().Count()).IsEqualTo(300);
        await Assert.That(publisher.Published.Order().ToList()).IsEquivalentTo(ids.Order().ToList());
        await Assert.That(await ScalarAsync<long>(api.ConnectionString, "SELECT count(*) FROM construction.outbox_messages WHERE published_at IS NULL", cancellationToken)).IsEqualTo(0L);
    }

    [Test]
    public async Task Relay_crash_after_publish_before_mark_causes_duplicate_not_loss(CancellationToken cancellationToken)
    {
        // The publish reaches SNS, then the relay dies before its transaction commits the mark.
        var publisher = new RecordingPublisher { FailAfterPublishing = 1 };
        using var api = await postgres.NewApiAsync(web => web.ConfigureTestServices(s => s.AddSingleton<IMessagePublisher>(publisher)));
        var id = (await InsertOutboxRowsAsync(api.ConnectionString, 1, cancellationToken)).Single();
        var relay = api.Services.GetRequiredService<OutboxRelay<ConstructionDbContext>>();

        await Assert.That(async () => await relay.PublishBatchAsync(cancellationToken)).Throws<InvalidOperationException>();
        await Assert.That(await ScalarAsync<long>(api.ConnectionString, $"SELECT count(*) FROM construction.outbox_messages WHERE id = '{id}' AND published_at IS NULL", cancellationToken)).IsEqualTo(1L);

        await Assert.That(await relay.PublishBatchAsync(cancellationToken)).IsEqualTo(1);

        // Published twice under one message ID (consumers deduplicate on it), marked once, and the failed attempt counted.
        await Assert.That(publisher.Published).IsEquivalentTo([id, id]);
        await Assert.That(await ScalarAsync<int>(api.ConnectionString, $"SELECT attempts FROM construction.outbox_messages WHERE id = '{id}' AND published_at IS NOT NULL", cancellationToken)).IsEqualTo(2);
    }

    [Test]
    [AsStaff("site-manager", Sub = TestTokens.SiteManagerA)]
    public async Task Milestone_completed_creates_stage_payment_through_the_queue(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync(RelayOn);
        using var client = api.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v2/units/{Plot2}/milestones/Roof/complete", new { }, cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        // Outbox → relay → in-memory SNS → payments queue → consumer: eventually, not within the request.
        var due = await EventuallyAsync(() => MilestoneEventTests.StagePaymentsAsync(api.ConnectionString, cancellationToken), r => r.Count > 0, cancellationToken);
        await Assert.That(due).IsEquivalentTo([("Roof", 79_500.00m, "GBP")]);
        var bus = api.Services.GetRequiredService<InMemoryMessageBus>();
        // Only this module's message: the extras consumer reacts to it with ExtrasUnlocked, which the extras relay
        // publishes on its own schedule, so the whole bus holds one or two messages depending on timing.
        await Assert.That(bus.Published.Where(p => p.Type == MessageTypes.MilestoneCompleted).Count()).IsEqualTo(1);
    }

    [Test]
    public async Task Expiry_writes_one_ReservationExpired_per_reservation_and_deposit_writes_DepositPaid(CancellationToken cancellationToken)
    {
        var stub = new StubStripe();
        using var api = await postgres.NewApiAsync(b =>
        {
            stub.Install(b);
            b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:WebhookSecret"] = StripeWebhooks.Secret }));
        });
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.BuyerA));
        using var reserved = await buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        await Assert.That(reserved.StatusCode).IsEqualTo(HttpStatusCode.Created);
        var reservation = System.Text.Json.JsonElement.Parse(await reserved.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();

        // Paid: the webhook's transaction writes DepositPaid, with the unit from Sales' public queries.
        using var stripe = api.CreateClient();
        stripe.DefaultRequestHeaders.Authorization = null;
        var payload = StripeWebhooks.SessionEvent("evt_outbox_1", "checkout.session.completed", "cs_outbox_1", reservation, Tenants.Demo);
        using var paid = await stripe.SendAsync(StripeWebhooks.Request(payload, StripeWebhooks.Sign(payload)), cancellationToken);
        await Assert.That(paid.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var deposit = await ScalarAsync<string>(api.ConnectionString, "SELECT payload::text FROM payments.outbox_messages WHERE type = 'DepositPaid'", cancellationToken);
        await Assert.That(deposit).Contains(reservation.ToString()).And.Contains($"\"unitId\": \"{Plot2}\"");

        // Expired: the confirmed reservation is left alone; a second, held one expires with exactly one row.
        await using (var setup = new NpgsqlConnection(api.ConnectionString))
        {
            await setup.OpenAsync(cancellationToken);
            await using var insert = new NpgsqlCommand($"""
                INSERT INTO sales.reservations (id, unit_id, buyer_id, reserved_at, expires_at, state, deposit_amount, deposit_currency, tenant_id)
                SELECT uuidv7(), id, gen_random_uuid(), now() - interval '9 days', now() - interval '1 day', 'Held|' || to_char(now() - interval '1 day', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'), 1000, 'GBP', tenant_id
                FROM sales.units WHERE id <> '{Plot2}' AND tenant_id = '{Tenants.Demo}' LIMIT 1
                """, setup);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var scope = api.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = Tenants.Demo;
            var expired = await scope.ServiceProvider.GetRequiredService<HomeBuild.Api.Modules.Sales.ReservationExpiry>().ExpireOverdueAsync(Tenants.Demo, DateTimeOffset.UtcNow, cancellationToken);
            await Assert.That(expired).IsEqualTo(1);
        }

        await Assert.That(await ScalarAsync<long>(api.ConnectionString, "SELECT count(*) FROM sales.outbox_messages WHERE type = 'ReservationExpired'", cancellationToken)).IsEqualTo(1L);
        await Assert.That(await ScalarAsync<long>(api.ConnectionString, $"SELECT count(*) FROM sales.outbox_messages WHERE payload->>'reservationId' = '{reservation}'", cancellationToken)).IsEqualTo(0L);
    }

    /// <summary>The relays run on their own, as in the API; test hosts have them off by default.</summary>
    internal static void RelayOn(IWebHostBuilder web) => web.UseSetting("Messaging:RelayEnabled", "true");

    /// <summary>Polls until the condition holds; the relay and the consumer run on their own loops.</summary>
    internal static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> done, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var value = await read();
            if (done(value) || DateTime.UtcNow > deadline)
            {
                return value;
            }

            await Task.Delay(100, cancellationToken);
        }
    }

    internal static async Task<List<Guid>> InsertOutboxRowsAsync(string connectionString, int count, CancellationToken cancellationToken)
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.CreateVersion7()).ToList();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO construction.outbox_messages (id, type, payload, tenant_id, occurred_at, attempts)
            SELECT id, 'MilestoneCompleted', '{}'::jsonb, @tenant, now() + (ordinality * interval '1 microsecond'), 0
            FROM unnest(@ids) WITH ORDINALITY AS t(id, ordinality)
            """, connection);
        command.Parameters.AddWithValue("tenant", Tenants.Demo);
        command.Parameters.AddWithValue("ids", ids.ToArray());
        await command.ExecuteNonQueryAsync(cancellationToken);
        return ids;
    }

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Records every publish; optionally slow, or throwing after the Nth publish (it reached SNS, then the process died).</summary>
    internal sealed class RecordingPublisher : IMessagePublisher
    {
        private int remainingBeforeFailure = -1;

        public ConcurrentQueue<Guid> Published { get; } = new();

        public ConcurrentDictionary<Guid, string?> TraceParents { get; } = new();

        public TimeSpan Delay { get; init; }

        public int FailAfterPublishing { init => remainingBeforeFailure = value; }

        public async Task PublishAsync(Guid messageId, string type, string payload, string? traceParent, CancellationToken cancellationToken)
        {
            await Task.Delay(Delay, cancellationToken);
            Published.Enqueue(messageId);
            TraceParents[messageId] = traceParent;
            if (Interlocked.Decrement(ref remainingBeforeFailure) == 0)
            {
                throw new InvalidOperationException("Crashed after publishing, before the mark committed.");
            }
        }
    }
}