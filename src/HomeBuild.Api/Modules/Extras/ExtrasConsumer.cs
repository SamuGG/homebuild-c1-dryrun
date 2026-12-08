using System.Text.Json;

using HomeBuild.Api.Tenancy;
using HomeBuild.Domain.Construction;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Npgsql;

namespace HomeBuild.Api.Modules.Extras;

/// <summary>
/// C10 Lab 1: <c>MilestoneCompleted</c> on <c>homebuild-extras</c>. Keeps Extras' copy of each unit's latest milestone and
/// version, and writes <c>ExtrasUnlocked</c> (only the extras this milestone opened) to Extras' outbox in the same transaction.
/// Never asks Construction. A duplicate (the inbox key) or an older version (Card 27) changes nothing.
/// </summary>
internal sealed partial class ExtrasConsumer(IServiceScopeFactory scopes, IQueueClient queues, TimeProvider clock,
    IOptions<MessagingOptions> messaging, ILogger<ExtrasConsumer> logger)
    : QueueConsumer(queues, new QueueConsumerOptions(string.IsNullOrEmpty(messaging.Value.ExtrasQueueUrl) ? DefaultQueue : messaging.Value.ExtrasQueueUrl)
    {
        VisibilityTimeout = TimeSpan.FromSeconds(30), // the stack's: one small transaction per event
    }, logger)
{
    public const string DefaultQueue = "homebuild-extras";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // On AWS the consumer needs the queue's URL; without it the API doesn't consume extras.
        if (messaging.Value.UsesAws && string.IsNullOrEmpty(messaging.Value.ExtrasQueueUrl))
        {
            return;
        }

        await base.ExecuteAsync(stoppingToken);
    }

    /// <summary>Public for tests, which deliver messages directly (as C9's consumer tests do).</summary>
    public async Task<ExtrasOutcome> ProcessAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        if (message.Type != MessageTypes.MilestoneCompleted)
        {
            throw new PermanentMessageException($"The extras queue receives MilestoneCompleted only, not '{message.Type}'.");
        }

        MilestoneCompletedMessage completed;
        try
        {
            completed = JsonSerializer.Deserialize<MilestoneCompletedMessage>(message.Body, MessageJson.Options)
                ?? throw new PermanentMessageException("Empty MilestoneCompleted message.");
        }
        catch (JsonException e)
        {
            throw new PermanentMessageException($"Not a MilestoneCompleted message: {e.Message}");
        }

        if (!Enum.TryParse<Milestone>(completed.Milestone, out var milestone) || completed.TenantId == Guid.Empty)
        {
            throw new PermanentMessageException($"Unknown milestone '{completed.Milestone}' or no tenant.");
        }

        await using var scope = scopes.CreateAsyncScope();
        // No token behind a message: the tenant comes from the message, before any table under row-level security is touched.
        scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = completed.TenantId;
        var db = scope.ServiceProvider.GetRequiredService<ExtrasDbContext>();
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear(); // each attempt starts clean (C8 Lab 4)
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var now = clock.GetUtcNow();
            if (message.MessageId != Guid.Empty)
            {
                db.InboxMessages.Add(new InboxMessage { MessageId = message.MessageId, Type = message.Type, ProcessedAt = now });
            }

            // Lock the unit's row so two events for one unit apply one after the other, never both from the same old version.
            // If there's no row yet, two first events can both insert: the loser gets 23505 on pk_unit_progress and is retried.
            var progress = await db.UnitProgress
                .FromSql($"SELECT * FROM extras.unit_progress WHERE unit_id = {completed.UnitId} FOR UPDATE")
                .FirstOrDefaultAsync(ct);
            if (progress is not null && completed.Version <= progress.Version)
            {
                // Card 27: an event older than (or as old as) what has been applied. Record it as processed, change nothing.
                return await CommitAsync(db, transaction, ExtrasOutcome.Stale, ct);
            }

            var development = completed.DevelopmentId ?? progress?.DevelopmentId;
            var extras = development is { } d ? await db.Extras.Where(e => e.DevelopmentId == d).ToListAsync(ct) : [];
            var openBefore = extras.Where(e => ExtrasRules.IsOpen(e, progress?.LatestMilestone)).Select(e => e.Id).ToHashSet();
            if (progress is null)
            {
                progress = new UnitProgress { UnitId = completed.UnitId };
                db.UnitProgress.Add(progress);
            }

            progress.DevelopmentId = development;
            progress.LatestMilestone = milestone;
            progress.Version = completed.Version;
            progress.UpdatedAt = now;

            var opened = extras.Where(e => ExtrasRules.IsOpen(e, milestone) && !openBefore.Contains(e.Id)).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
            if (opened.Count > 0)
            {
                db.OutboxMessages.Add(OutboxMessage.Create(MessageTypes.ExtrasUnlocked, completed.TenantId,
                    new ExtrasUnlockedMessage(completed.TenantId, completed.UnitId, development!.Value, milestone.ToString(), [.. opened.Select(e => e.Name)], completed.CompletedAt),
                    now));
            }

            return await CommitAsync(db, transaction, opened.Count > 0 ? ExtrasOutcome.Unlocked : ExtrasOutcome.Applied, ct);
        }, cancellationToken);
        Processed(logger, message.MessageId, completed.UnitId, milestone, completed.Version, outcome);
        return outcome;
    }

    protected override async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken) =>
        await ProcessAsync(message, cancellationToken);

    private static async Task<ExtrasOutcome> CommitAsync(ExtrasDbContext db, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        ExtrasOutcome outcome, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "pk_inbox_messages" })
        {
            await transaction.RollbackAsync(cancellationToken);
            return ExtrasOutcome.Duplicate; // the inbox key only: this message was processed before. Any other conflict throws, so the message is redelivered.
        }

        await transaction.CommitAsync(cancellationToken);
        return outcome;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Extras: MilestoneCompleted {MessageId} for unit {UnitId} ({Milestone}, version {Version}): {Outcome}")]
    private static partial void Processed(ILogger logger, Guid messageId, Guid unitId, Milestone milestone, long version, ExtrasOutcome outcome);
}

internal enum ExtrasOutcome
{
    /// <summary>Applied; no extra opened.</summary>
    Applied,

    /// <summary>Applied, and at least one extra opened (ExtrasUnlocked written).</summary>
    Unlocked,

    /// <summary>Older than the version already applied: ignored.</summary>
    Stale,

    /// <summary>Already processed (inbox).</summary>
    Duplicate,
}