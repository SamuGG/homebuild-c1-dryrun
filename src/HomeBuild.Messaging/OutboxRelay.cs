using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HomeBuild.Messaging;

/// <summary>
/// Publishes one module's outbox. Each batch is one transaction: select up to 50 unpublished rows in order with
/// <c>FOR UPDATE SKIP LOCKED</c>, publish each, mark them published, commit. This is the one external call kept inside a
/// transaction, on purpose: the row locks keep concurrent relays apart, and a crash between publish and commit leaves the
/// rows unpublished, so they are published again (a duplicate, which consumers expect), never lost.
/// </summary>
public sealed partial class OutboxRelay<TContext> : BackgroundService
    where TContext : DbContext, IHasOutbox
{
    public const int BatchSize = 50;

    private readonly IServiceScopeFactory scopes;
    private readonly IMessagePublisher publisher;
    private readonly TimeProvider clock;
    private readonly IOptions<MessagingOptions> options;
    private readonly ILogger<OutboxRelay<TContext>> logger;

    private volatile Progress? progress;

    public OutboxRelay(IServiceScopeFactory scopes, IMessagePublisher publisher, TimeProvider clock,
        IOptions<MessagingOptions> options, IMeterFactory meters, ILogger<OutboxRelay<TContext>> logger)
    {
        ArgumentNullException.ThrowIfNull(meters);
        (this.scopes, this.publisher, this.clock, this.options, this.logger) = (scopes, publisher, clock, options, logger);
        meters.Create(MessagingTelemetry.SourceName).CreateObservableGauge(MessagingTelemetry.OutboxAge, ObserveAge, unit: "s",
            description: "Age of the oldest outbox row that may still be unpublished, by module.");
    }

    /// <summary>
    /// As far as this relay can see, every row of the module's outbox older than <paramref name="PublishedUpTo"/> has been
    /// published. It can't see rows another relay has locked, and that relay reports them: with several, read the maximum.
    /// </summary>
    private sealed record Progress(string Module, DateTimeOffset PublishedUpTo);

    /// <summary>
    /// Read by the metrics exporter whenever it likes, so it never queries: the relay has just looked at the outbox anyway,
    /// and remembers how far it got. A relay that stops looking (it died, or the database is down) can't vouch for anything
    /// newer than its last look, so the age grows then too, instead of staying at a comfortable zero.
    /// </summary>
    private IEnumerable<Measurement<double>> ObserveAge() => progress is { } p
        ? [new(Math.Max(0, (clock.GetUtcNow() - p.PublishedUpTo).TotalSeconds), new KeyValuePair<string, object?>(MessagingTelemetry.ModuleTag, p.Module))]
        : [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.RelayEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // A full batch means more may be waiting: go again at once.
                if (await PublishBatchAsync(stoppingToken) == BatchSize)
                {
                    continue;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                RelayFailed(logger, e, typeof(TContext).Name);
            }

            await Task.Delay(options.Value.RelayInterval, clock, stoppingToken);
        }
    }

    /// <summary>One batch; the number of rows published. Public for the crash and concurrency tests.</summary>
    public async Task<int> PublishBatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        Guid? failing = null;
        using var poll = MessagingTelemetry.StartPoll("outbox");
        progress ??= new Progress(db.OutboxSchema, clock.GetUtcNow());
        try
        {
            // A user transaction runs under the execution strategy; a retried batch republishes, which consumers expect.
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var looked = clock.GetUtcNow();
#pragma warning disable EF1002 // The schema is a constant of the context type, not input.
                var batch = await db.OutboxMessages.FromSqlRaw($"""
                    SELECT * FROM {db.OutboxSchema}.outbox_messages
                    WHERE published_at IS NULL
                    ORDER BY occurred_at
                    LIMIT {BatchSize}
                    FOR UPDATE SKIP LOCKED
                    """).ToListAsync(ct);
#pragma warning restore EF1002
                progress = new Progress(db.OutboxSchema, batch.Count > 0 ? batch[0].OccurredAt : looked);
                var now = clock.GetUtcNow();
                foreach (var message in batch)
                {
                    failing = message.Id;
                    using var span = MessagingTelemetry.StartPublish(message);
                    try
                    {
                        await publisher.PublishAsync(message.Id, message.Type, message.Payload, span?.Id ?? message.TraceParent, ct);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        span?.SetStatus(ActivityStatusCode.Error, e.Message);
                        throw;
                    }

                    message.PublishedAt = now;
                    message.Attempts++;
                }

                // Back to the look itself: each publish belonged to its own row's trace.
                Activity.Current = poll;

                failing = null;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                // After a full batch more rows may be waiting, all of them at least as new as this one's last.
                progress = new Progress(db.OutboxSchema, batch.Count == BatchSize ? batch[^1].OccurredAt : looked);
                return batch.Count;
            }, cancellationToken);
        }
        catch (Exception e) when (failing is { } id && e is not OperationCanceledException)
        {
            // The batch rolled back. Count the attempt on the row that failed, outside it, so a stuck row shows up.
            db.ChangeTracker.Clear();
            await db.OutboxMessages.Where(m => m.Id == id).ExecuteUpdateAsync(u => u.SetProperty(m => m.Attempts, m => m.Attempts + 1), CancellationToken.None);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox relay for {Context} failed; the batch rolled back and will be published again")]
    private static partial void RelayFailed(ILogger logger, Exception exception, string context);
}