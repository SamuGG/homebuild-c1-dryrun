using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using HomeBuild.Api.Events;
using HomeBuild.Api.Messaging;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;
using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Extras;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C7 Lab 5: MilestoneCompleted, dispatched after commit to handlers in other modules.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class MilestoneEventTests(PostgresFixture postgres)
{
    // Riverside plot 2 (£265,000, "percentage" schedule: 10/20/30/40): Foundations and Frame done, Roof in progress.
    public const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";

    // C9 Lab 2: Completing_milestone_creates_stage_payment_due became OutboxTests.Milestone_completed_creates_stage_payment_through_the_queue.

    [Test]
    public async Task Event_not_dispatched_when_transaction_rolls_back(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = Tenants.Demo;
            var db = scope.ServiceProvider.GetRequiredService<ConstructionDbContext>();
            // C8 Lab 4: a user transaction runs under the execution strategy.
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var progress = await db.BuildProgress.SingleAsync(b => b.UnitId == new UnitId(Guid.Parse(Plot2)), ct);
                await Assert.That(progress.Complete(Milestone.Roof, TestTokens.SiteManagerA, DateTimeOffset.UtcNow).Value).IsTypeOf<MilestoneChanged>();
                await db.SaveChangesAsync(ct);
                await transaction.RollbackAsync(ct);
            }, cancellationToken);
        }

        await Assert.That(await StagePaymentsAsync(api.ConnectionString, cancellationToken)).IsEmpty();
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var status = new NpgsqlCommand($"SELECT milestones->2->>'Status' FROM construction.build_progress WHERE unit_id = '{Plot2}'", connection);
        await Assert.That(await status.ExecuteScalarAsync(cancellationToken)).IsEqualTo("InProgress");
    }

    [Test]
    public async Task Handler_is_idempotent(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        var completed = new MilestoneCompleted(new UnitId(Guid.Parse(Plot2)), Milestone.Roof, new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var handlers = new List<string>();
        foreach (var _ in Enumerable.Range(0, 2))
        {
            // A fresh scope each time, as two deliveries of the same event would get.
            await using var scope = api.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = Tenants.Demo;
            foreach (var handler in scope.ServiceProvider.GetServices<IDomainEventHandler<MilestoneCompleted>>())
            {
                handlers.Add(handler.GetType().Name);
                await handler.HandleAsync(completed, cancellationToken);
            }
        }

        // C9 Lab 2: Payments consumes the queue, so deliver its message twice the same way. C9 Lab 6: Notifications moved to the
        // Lambda (NotificationHandlerTests). C10 Lab 1: Extras consumes its own queue, so no in-process handler is left.
        await Assert.That(handlers).IsEmpty();
        var consumer = api.Services.GetRequiredService<PaymentsConsumer>();
        var message = new ReceivedMessage("r", Guid.CreateVersion7(), MessageTypes.MilestoneCompleted,
            System.Text.Json.JsonSerializer.Serialize(new MilestoneCompletedMessage(Tenants.Demo, completed.UnitId.Value, "Roof", completed.CompletedAt, 1), MessageJson.Options), 1);
        await consumer.HandleAsync(message, cancellationToken);
        await consumer.HandleAsync(message with { ReceiveCount = 2 }, cancellationToken);
        await Assert.That(await StagePaymentsAsync(api.ConnectionString, cancellationToken)).IsEquivalentTo([("Roof", 79_500.00m, "GBP")]);
        var extras = api.Services.GetRequiredService<ExtrasConsumer>();
        var extrasMessage = message with { Body = System.Text.Json.JsonSerializer.Serialize(new MilestoneCompletedMessage(Tenants.Demo, completed.UnitId.Value, "Roof", completed.CompletedAt, 1, Guid.Parse(ExtrasTests.Development)), MessageJson.Options) };
        await Assert.That(await extras.ProcessAsync(extrasMessage, cancellationToken)).IsEqualTo(ExtrasOutcome.Unlocked);
        await Assert.That(await extras.ProcessAsync(extrasMessage with { ReceiveCount = 2 }, cancellationToken)).IsEqualTo(ExtrasOutcome.Duplicate);
    }

    [Test]
    public async Task Buyer_view_has_no_internal_fields(CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.BuyerA));
        using var siteManager = api.CreateClient();
        siteManager.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("site-manager", TestTokens.SiteManagerA));
        using var reserved = await buyer.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        await Assert.That(reserved.StatusCode).IsEqualTo(HttpStatusCode.Created);

        using var completed = await siteManager.PostAsJsonAsync($"/v2/units/{Plot2}/milestones/Roof/complete", new { }, cancellationToken);
        var buyerJson = await buyer.GetStringAsync("/v2/me/progress", cancellationToken);
        var board = await siteManager.GetFromJsonAsync<JsonElement>("/v2/developments/0199a4f0-0000-7000-8000-000000000001/board", cancellationToken);

        await Assert.That(completed.StatusCode).IsEqualTo(HttpStatusCode.OK);
        // Both views moved on: the buyer in plain words, the staff with stage, notes and who signed off.
        using var home = JsonDocument.Parse(buyerJson);
        var mine = home.RootElement.EnumerateArray().Single();
        await Assert.That(mine.GetProperty("progress").GetString()).IsEqualTo("Wiring and plumbing are going in");
        var plot = board.GetProperty("units").EnumerateArray().Single(u => u.GetProperty("plotNumber").GetInt32() == 2);
        await Assert.That(plot.GetProperty("stage").GetString()).IsEqualTo("First fix");
        await Assert.That(plot.GetProperty("signedOffBy").GetString()).IsEqualTo(TestTokens.SiteManagerA);
        // The buyer's DTO carries none of the staff fields, nor the payment detail behind them.
        var names = mine.EnumerateObject().Select(p => p.Name).ToList();
        await Assert.That(names).IsEquivalentTo(["reservationId", "plotNumber", "reservationState", "holdExpiresAt", "progress", "percentComplete", "documents", "paymentNotice"]);
        foreach (var internalField in new[] { "siteNotes", "signedOffBy", "completedBy", "stageIndex", "plannedOn", "amount", "site-manager" })
        {
            await Assert.That(buyerJson).DoesNotContain(internalField);
        }
    }

    /// <summary>C7 Lab 5 Break: a handler that throws. C10 Lab 1: the only in-process handler (Extras now consumes a queue).</summary>
    private sealed class ThrowingHandler : IDomainEventHandler<MilestoneCompleted>
    {
        public Task HandleAsync(MilestoneCompleted domainEvent, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Handler failed on purpose.");
    }

    [Test]
    [AsStaff("site-manager", Sub = TestTokens.SiteManagerA)]
    public async Task Failing_handler_neither_undoes_the_milestone_nor_stops_the_others(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync(web => OutboxTests.RelayOn(web.ConfigureTestServices(services =>
        {
            // C9 Lab 2 and C10 Lab 1: Payments and Extras consume queues, so this is the only in-process handler.
            services.AddScoped<IDomainEventHandler<MilestoneCompleted>, ThrowingHandler>();
        })));
        using var client = api.CreateClient();

        using var response = await client.PostAsJsonAsync($"/v2/units/{Plot2}/milestones/Roof/complete", new { }, cancellationToken);

        // The milestone committed before any handler ran: the caller gets 200 and the change stands.
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        // The stage payment arrives through the outbox and the payments queue, unaffected by the in-process failure.
        await Assert.That(await OutboxTests.EventuallyAsync(() => StagePaymentsAsync(api.ConnectionString, cancellationToken), r => r.Count > 0, cancellationToken)).Count().IsEqualTo(1);
        // C10 Lab 1: Extras' read model is unaffected too, through its own queue.
        await Assert.That(await OutboxTests.EventuallyAsync(() => ExtrasTests.LatestMilestoneAsync(api.ConnectionString, Plot2, cancellationToken), m => m == "Roof", cancellationToken)).IsEqualTo("Roof");
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var status = new NpgsqlCommand($"SELECT milestones->2->>'Status' FROM construction.build_progress WHERE unit_id = '{Plot2}'", connection);
        await Assert.That(await status.ExecuteScalarAsync(cancellationToken)).IsEqualTo("Completed");
    }

    public static async Task<List<(string Milestone, decimal Amount, string Currency)>> StagePaymentsAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT milestone, amount, currency FROM payments.stage_payments_due WHERE unit_id = @unit", connection);
        command.Parameters.AddWithValue("unit", Guid.Parse(Plot2));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<(string, decimal, string)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add((reader.GetString(0), reader.GetDecimal(1), reader.GetString(2)));
        }

        return rows;
    }
}