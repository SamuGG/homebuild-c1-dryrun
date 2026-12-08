using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

using Amazon;
using Amazon.Scheduler;
using Amazon.Scheduler.Model;

using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain.Aftercare;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Modules.Aftercare;

/// <summary>
/// C10 Lab 5: one-time schedules for snag reminders on C9's <c>homebuild-scheduled</c> queue (C9 Lab 5's pattern), created
/// after the commit and deleted when the condition clears, best effort: the handler re-checks the snag when one fires.
/// </summary>
internal interface ISnagSchedules
{
    Task CreateAsync(string name, DateTimeOffset at, ScheduledMessage message, CancellationToken cancellationToken);

    Task DeleteAsync(string name, CancellationToken cancellationToken);
}

internal static class SnagScheduleNames
{
    public static string Acknowledge(Guid snagId) => $"snag-ack-{snagId}"; // 45 characters: the limit is 64

    public static string Visit(Guid snagId) => $"snag-visit-{snagId}";

    public static string Body(ScheduledMessage message) => JsonSerializer.Serialize(message, MessageJson.Options);
}

internal sealed class EventBridgeSnagSchedules(IOptions<SchedulingOptions> scheduling, IOptions<MessagingOptions> messaging, TimeProvider clock)
    : ISnagSchedules, IDisposable
{
    /// <summary>EventBridge won't take an at() in the past; "at once" is the next minute.</summary>
    public static readonly TimeSpan Soonest = TimeSpan.FromMinutes(1);

    private readonly AmazonSchedulerClient scheduler = new(MessagingCredentials.For(messaging.Value), RegionEndpoint.GetBySystemName(messaging.Value.Region));

    public async Task CreateAsync(string name, DateTimeOffset at, ScheduledMessage message, CancellationToken cancellationToken)
    {
        var options = scheduling.Value;
        var soonest = clock.GetUtcNow() + Soonest;
        var request = new CreateScheduleRequest
        {
            Name = name,
            GroupName = options.Group,
            ScheduleExpression = $"at({(at > soonest ? at : soonest).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)})",
            ScheduleExpressionTimezone = "UTC",
            FlexibleTimeWindow = new FlexibleTimeWindow { Mode = FlexibleTimeWindowMode.OFF },
            ActionAfterCompletion = ActionAfterCompletion.DELETE,
            Target = new Target { Arn = options.QueueArn, RoleArn = options.SchedulerRoleArn, Input = SnagScheduleNames.Body(message) },
        };
        try
        {
            await scheduler.CreateScheduleAsync(request, cancellationToken);
        }
        catch (ConflictException)
        {
            // A visit rescheduled: the old schedule goes, the new one replaces it (the API may not UpdateSchedule).
            await DeleteAsync(name, cancellationToken);
            await scheduler.CreateScheduleAsync(request, cancellationToken);
        }
    }

    public async Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            await scheduler.DeleteScheduleAsync(new DeleteScheduleRequest { Name = name, GroupName = scheduling.Value.Group }, cancellationToken);
        }
        catch (ResourceNotFoundException)
        {
            // Already fired (ActionAfterCompletion = DELETE) or never created.
        }
    }

    public void Dispose() => scheduler.Dispose();
}

/// <summary>Snag schedules in memory for tests: <see cref="Fire"/> delivers one to the in-memory scheduled queue, as AWS would.</summary>
internal sealed class InMemorySnagSchedules(InMemoryMessageBus bus) : ISnagSchedules
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, ScheduledMessage Message)> schedules = new();

    public DateTimeOffset? At(string name) => schedules.TryGetValue(name, out var s) ? s.At : null;

    public Task CreateAsync(string name, DateTimeOffset at, ScheduledMessage message, CancellationToken cancellationToken)
    {
        schedules[name] = (at, message);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        schedules.TryRemove(name, out _);
        return Task.CompletedTask;
    }

    /// <summary>The schedule fires (and deletes itself). <paramref name="keep"/>: fire a copy and keep it, as a late or repeated delivery would.</summary>
    public bool Fire(string name, bool keep = false)
    {
        var found = keep ? schedules.TryGetValue(name, out var s) : schedules.TryRemove(name, out s);
        if (found)
        {
            bus.Send(InMemoryReservationSchedules.Queue, SnagScheduleNames.Body(s.Message));
        }

        return found;
    }
}

/// <summary>After the commit: which reminder to set or clear for a transition. Failures are logged, never fail the request.</summary>
internal sealed partial class SnagReminderScheduling(ISnagSchedules schedules, AftercareTime time, TimeProvider clock, ILogger<SnagReminderScheduling> logger)
{
    public async Task AfterAsync(Guid tenantId, Snag snag, SnagAction action, CancellationToken cancellationToken)
    {
        try
        {
            switch (action)
            {
                case SnagAction.Report:
                    await schedules.CreateAsync(SnagScheduleNames.Acknowledge(snag.Id), time.AcknowledgeReminderAt(snag.UpdatedAt),
                        new ScheduledMessage(MessageTypes.SnagAcknowledgeDue, tenantId, SnagId: snag.Id), cancellationToken);
                    break;
                case SnagAction.Acknowledge:
                    await schedules.DeleteAsync(SnagScheduleNames.Acknowledge(snag.Id), cancellationToken);
                    break;
                case SnagAction.Schedule when snag.VisitOn is { } visit:
                    await schedules.CreateAsync(SnagScheduleNames.Visit(snag.Id), AftercareTime.VisitReminderAt(visit, clock.GetUtcNow()),
                        new ScheduledMessage(MessageTypes.SnagVisitDue, tenantId, SnagId: snag.Id, VisitOn: visit), cancellationToken);
                    break;
                case SnagAction.Fix:
                    await schedules.DeleteAsync(SnagScheduleNames.Visit(snag.Id), cancellationToken);
                    break;
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ScheduleFailed(logger, e, action, snag.Id);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The reminder schedule after {Action} on snag {SnagId} failed; the handler re-checks the snag if a stale one fires")]
    private static partial void ScheduleFailed(ILogger logger, Exception exception, SnagAction action, Guid snagId);
}

internal enum ReminderOutcome
{
    Sent,
    NoLongerNeeded,
    NotFound,
}

/// <summary>When a reminder's schedule fires: re-read the snag, and only if the condition still holds, write the reminder to the outbox.</summary>
internal sealed class SnagReminderHandler(AftercareDbContext db, ITenantContext tenant, TimeProvider clock)
{
    public async Task<ReminderOutcome> HandleAsync(ScheduledMessage message, CancellationToken cancellationToken) =>
        // One transaction, the snag's row locked: the re-check and the reminder can't interleave with an Acknowledge. (Also,
        // a lone INSERT saved outside a transaction gets TenantCommandInterceptor's SET LOCAL prefix and EF reads 0 rows.)
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            var tenantId = tenant.TenantId!.Value;
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var snag = await db.Snags.FromSql($"SELECT * FROM aftercare.snags WHERE id = {message.SnagId} FOR UPDATE").AsNoTracking().FirstOrDefaultAsync(ct);
            if (snag is null)
            {
                return ReminderOutcome.NotFound;
            }

            var now = clock.GetUtcNow();
            var (type, still) = message.Type switch
            {
                MessageTypes.SnagAcknowledgeDue => (MessageTypes.SnagAcknowledgementOverdue, snag.State == new Reported().Name),
                MessageTypes.SnagVisitDue => (MessageTypes.SnagVisitTomorrow,
                    snag.State == new Scheduled().Name && snag.VisitOn == message.VisitOn && snag.VisitOn >= AftercareTime.LondonDate(now)),
                _ => throw new PermanentMessageException($"Not a snag reminder: '{message.Type}'."),
            };
            if (!still)
            {
                return ReminderOutcome.NoLongerNeeded;
            }

            db.OutboxMessages.Add(OutboxMessage.Create(type, tenantId,
                new SnagReminderMessage(tenantId, snag.Id, snag.UnitId, snag.DevelopmentId, snag.Area, now, snag.VisitOn), now));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return ReminderOutcome.Sent;
        }, cancellationToken);
}