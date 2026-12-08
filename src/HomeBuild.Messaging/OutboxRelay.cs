using System.Diagnostics;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HomeBuild.Messaging;

/// <summary>
/// C9 Lab 2: publishes one module's outbox. Each batch is one transaction: select up to 50 unpublished rows in order with
/// <c>FOR UPDATE SKIP LOCKED</c>, publish each, mark them published, commit. This is the one external call kept inside a
/// transaction, on purpose: the row locks keep concurrent relays apart, and a crash between publish and commit leaves the
/// rows unpublished, so they are published again (a duplicate, which consumers expect), never lost.
/// </summary>
public sealed partial class OutboxRelay<TContext>(IServiceScopeFactory scopes, IMessagePublisher publisher, TimeProvider clock,
    IOptions<MessagingOptions> options, ILogger<OutboxRelay<TContext>> logger) : BackgroundService
    where TContext : DbContext, IHasOutbox
{
    public const int BatchSize = 50;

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
        try
        {
            // C8 Lab 4: a user transaction runs under the execution strategy; a retried batch republishes, which consumers expect.
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
#pragma warning disable EF1002 // The schema is a constant of the context type, not input.
                var batch = await db.OutboxMessages.FromSqlRaw($"""
                    SELECT * FROM {db.OutboxSchema}.outbox_messages
                    WHERE published_at IS NULL
                    ORDER BY occurred_at
                    LIMIT {BatchSize}
                    FOR UPDATE SKIP LOCKED
                    """).ToListAsync(ct);
#pragma warning restore EF1002
                var now = clock.GetUtcNow();
                foreach (var message in batch)
                {
                    failing = message.Id;
                    using var span = MessagingTelemetry.StartPublish(message.Id, message.Type); // C11 Lab 6
                    try
                    {
                        await publisher.PublishAsync(message.Id, message.Type, message.Payload, ct);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        span?.SetStatus(ActivityStatusCode.Error, e.Message);
                        throw;
                    }

                    message.PublishedAt = now;
                    message.Attempts++;
                }

                failing = null;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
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