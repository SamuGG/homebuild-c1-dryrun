using System.Text.Json;

using HomeBuild.Api.Idempotency;
using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Payments.Reconciliation;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Messaging;

/// <summary>
/// C9 Lab 5: the <c>homebuild-scheduled</c> queue, fed by EventBridge Scheduler. A schedule's SQS target can't set message
/// attributes, so the type is read from the body. Every handler decides from current state: a schedule can fire late or twice.
/// </summary>
internal sealed partial class ScheduledConsumer(IServiceScopeFactory scopes, IQueueClient queues, TimeProvider clock,
    IOptions<SchedulingOptions> scheduling, IOptions<MessagingOptions> messaging, ILogger<ScheduledConsumer> logger)
    : QueueConsumer(queues, new QueueConsumerOptions(string.IsNullOrEmpty(scheduling.Value.QueueUrl) ? InMemoryReservationSchedules.Queue : scheduling.Value.QueueUrl)
    {
        Processors = 2,
        Buffer = 2,
        VisibilityTimeout = TimeSpan.FromSeconds(300), // the stack's scheduled queue: reconciliation reads Stripe and every tenant
    }, logger)
{
    /// <summary>Outbox rows published longer ago than this are deleted by the hourly cleanup.</summary>
    public static readonly TimeSpan OutboxRetention = TimeSpan.FromDays(7);

    /// <summary>Idempotency keys older than this are deleted (C8 Lab 3: a retry comes within minutes, not days).</summary>
    public static readonly TimeSpan IdempotencyRetention = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // On AWS the consumer needs the queue's URL; without it the API doesn't consume scheduled work.
        if (messaging.Value.UsesAws && string.IsNullOrEmpty(scheduling.Value.QueueUrl))
        {
            return;
        }

        await base.ExecuteAsync(stoppingToken);
    }

    protected override async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        ScheduledMessage? scheduled;
        try
        {
            scheduled = JsonSerializer.Deserialize<ScheduledMessage>(message.Body, MessageJson.Options);
        }
        catch (JsonException e)
        {
            throw new PermanentMessageException($"Not a scheduled message: {e.Message}");
        }

        switch (scheduled?.Type)
        {
            case MessageTypes.ReservationExpiryDue:
                await ExpireAsync(scheduled, cancellationToken);
                break;
            case MessageTypes.ReconciliationDue:
                await ReconcileAsync(cancellationToken);
                break;
            case MessageTypes.CleanupDue:
                await CleanUpAsync(cancellationToken);
                break;
            case MessageTypes.SnagAcknowledgeDue or MessageTypes.SnagVisitDue:
                await RemindAsync(scheduled, cancellationToken);
                break;
            default:
                throw new PermanentMessageException($"Unknown scheduled message type '{scheduled?.Type}'.");
        }
    }

    private async Task ExpireAsync(ScheduledMessage message, CancellationToken cancellationToken)
    {
        if (message.TenantId is not { } tenantId || tenantId == Guid.Empty || message.ReservationId is not { } reservation || reservation == Guid.Empty)
        {
            throw new PermanentMessageException("ReservationExpiryDue without a tenant or a reservation.");
        }

        await using var scope = scopes.CreateAsyncScope();
        // No token behind a schedule: the tenant comes from the message, before any table under row-level security is touched.
        scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = tenantId;
        var outcome = await scope.ServiceProvider.GetRequiredService<ReservationExpiry>()
            .ExpireAsync(tenantId, new ReservationId(reservation), clock.GetUtcNow(), cancellationToken);
        ExpiryHandled(logger, reservation, outcome);
    }

    private async Task RemindAsync(ScheduledMessage message, CancellationToken cancellationToken)
    {
        if (message.TenantId is not { } tenantId || tenantId == Guid.Empty || message.SnagId is not { } snag || snag == Guid.Empty)
        {
            throw new PermanentMessageException($"{message.Type} without a tenant or a snag.");
        }

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = tenantId;
        var outcome = await scope.ServiceProvider.GetRequiredService<HomeBuild.Api.Modules.Aftercare.SnagReminderHandler>().HandleAsync(message, cancellationToken);
        ReminderHandled(logger, message.Type, snag, outcome);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Type} for snag {SnagId}: {Outcome}")]
    private static partial void ReminderHandled(ILogger logger, string type, Guid snagId, HomeBuild.Api.Modules.Aftercare.ReminderOutcome outcome);

    private async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        // C8 Lab 6's comparison over the last two days (a nightly run overlaps the previous one).
        ReconciliationReport report;
        await using (var scope = scopes.CreateAsyncScope())
        {
            report = await scope.ServiceProvider.GetRequiredService<Reconciler>().RunAsync(now.AddDays(-2), now, cancellationToken);
        }

        Reconciled(logger, report.StripeSessions, report.Deposits, report.StripeRefunds, report.Refunds, report.Mismatches.Count);

        // The safety net for a schedule that never fired: held reservations past their hold end, per tenant.
        List<Guid> tenants;
        await using (var scope = scopes.CreateAsyncScope())
        {
            tenants = await scope.ServiceProvider.GetRequiredService<TenancyDbContext>().Memberships.AsNoTracking()
                .Select(m => m.TenantId).Distinct().ToListAsync(cancellationToken);
        }

        var expired = 0;
        foreach (var tenant in tenants)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = tenant;
            expired += await scope.ServiceProvider.GetRequiredService<ReservationExpiry>().ExpireOverdueAsync(tenant, now, cancellationToken);
        }

        OverdueExpired(logger, expired);
    }

    private async Task CleanUpAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var keyCutoff = now - IdempotencyRetention;
        var keys = await scope.ServiceProvider.GetRequiredService<IdempotencyDbContext>().Keys
            .Where(k => k.CreatedAt < keyCutoff).ExecuteDeleteAsync(cancellationToken);

        // Outbox tables have no row-level security (the relay reads every tenant's rows). The worker host cleans its own
        // schema's outbox and inbox; the API owns no inbox (its consumers are idempotent through their own keys).
        var cutoff = now - OutboxRetention;
        var outbox = 0;
        outbox += await scope.ServiceProvider.GetRequiredService<SalesDbContext>().Database
            .ExecuteSqlAsync($"DELETE FROM sales.outbox_messages WHERE published_at < {cutoff}", cancellationToken);
        outbox += await scope.ServiceProvider.GetRequiredService<ConstructionDbContext>().Database
            .ExecuteSqlAsync($"DELETE FROM construction.outbox_messages WHERE published_at < {cutoff}", cancellationToken);
        outbox += await scope.ServiceProvider.GetRequiredService<PaymentsOutboxContext>().Database
            .ExecuteSqlAsync($"DELETE FROM payments.outbox_messages WHERE published_at < {cutoff}", cancellationToken);
        CleanedUp(logger, keys, outbox);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Expiry for reservation {ReservationId}: {Outcome}")]
    private static partial void ExpiryHandled(ILogger logger, Guid reservationId, ExpiryOutcome outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "Nightly reconciliation: {StripeSessions} Stripe sessions, {Deposits} deposits, {StripeRefunds} Stripe refunds, {Refunds} refunds, {Mismatches} mismatches")]
    private static partial void Reconciled(ILogger logger, int stripeSessions, int deposits, int stripeRefunds, int refunds, int mismatches);

    [LoggerMessage(Level = LogLevel.Information, Message = "Nightly reconciliation expired {Count} overdue held reservation(s) whose schedule never fired")]
    private static partial void OverdueExpired(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hourly cleanup: {Keys} idempotency key(s), {Outbox} published outbox row(s) deleted")]
    private static partial void CleanedUp(ILogger logger, int keys, int outbox);
}