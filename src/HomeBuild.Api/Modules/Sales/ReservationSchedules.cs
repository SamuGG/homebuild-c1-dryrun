using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

using Amazon;
using Amazon.Scheduler;
using Amazon.Scheduler.Model;

using HomeBuild.Domain;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>C9 Lab 5: the scheduling stack's outputs (<c>HomeBuild-Scheduling</c>). Unset: schedules are kept in memory (tests).</summary>
internal sealed class SchedulingOptions
{
    /// <summary>ScheduledQueueUrl: the API consumes it.</summary>
    public string? QueueUrl { get; set; }

    /// <summary>The same queue's ARN: a schedule's target.</summary>
    public string? QueueArn { get; set; }

    /// <summary>SchedulerRoleArn: EventBridge Scheduler assumes it to deliver (the API may pass only this role).</summary>
    public string? SchedulerRoleArn { get; set; }

    public string Group { get; set; } = "homebuild";

    public bool UsesAws => !string.IsNullOrEmpty(QueueArn);
}

/// <summary>
/// C9 Lab 5: one one-time schedule per held reservation, at its hold end, sending <c>ReservationExpiryDue</c>. Deleted when
/// the deposit is paid or the reservation cancelled, after the commit and on a best-effort basis: the expiry handler checks
/// the reservation's state, so a schedule that survives does nothing.
/// </summary>
internal interface IReservationSchedules
{
    Task ScheduleExpiryAsync(Guid tenantId, ReservationId reservationId, DateTimeOffset at, CancellationToken cancellationToken);

    Task DeleteExpiryAsync(ReservationId reservationId, CancellationToken cancellationToken);
}

internal static class ReservationScheduleNames
{
    public static string For(ReservationId id) => $"reservation-{id.Value}"; // 48 characters: the limit is 64

    public static string Body(Guid tenantId, ReservationId id) =>
        JsonSerializer.Serialize(new ScheduledMessage(MessageTypes.ReservationExpiryDue, tenantId, id.Value), MessageJson.Options);
}

internal sealed class EventBridgeReservationSchedules(IOptions<SchedulingOptions> scheduling, IOptions<MessagingOptions> messaging)
    : IReservationSchedules, IDisposable
{
    // The API's role (homebuild-api-messaging) may create and delete schedules in the group and pass the scheduler role.
    private readonly AmazonSchedulerClient scheduler = new(MessagingCredentials.For(messaging.Value), RegionEndpoint.GetBySystemName(messaging.Value.Region));

    public async Task ScheduleExpiryAsync(Guid tenantId, ReservationId reservationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var options = scheduling.Value;
        await scheduler.CreateScheduleAsync(new CreateScheduleRequest
        {
            Name = ReservationScheduleNames.For(reservationId),
            GroupName = options.Group,
            // at() takes a local time with no offset; the time zone says which.
            ScheduleExpression = $"at({at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)})",
            ScheduleExpressionTimezone = "UTC",
            FlexibleTimeWindow = new FlexibleTimeWindow { Mode = FlexibleTimeWindowMode.OFF },
            ActionAfterCompletion = ActionAfterCompletion.DELETE,
            Target = new Target
            {
                Arn = options.QueueArn,
                RoleArn = options.SchedulerRoleArn,
                Input = ReservationScheduleNames.Body(tenantId, reservationId),
            },
        }, cancellationToken);
    }

    public async Task DeleteExpiryAsync(ReservationId reservationId, CancellationToken cancellationToken)
    {
        try
        {
            await scheduler.DeleteScheduleAsync(new DeleteScheduleRequest { Name = ReservationScheduleNames.For(reservationId), GroupName = scheduling.Value.Group }, cancellationToken);
        }
        catch (ResourceNotFoundException)
        {
            // Already fired (ActionAfterCompletion = DELETE) or never created: nothing to delete.
        }
    }

    public void Dispose() => scheduler.Dispose();
}

/// <summary>Schedules in memory for tests: <see cref="FireAsync"/> delivers one to the in-memory scheduled queue, as AWS would.</summary>
internal sealed class InMemoryReservationSchedules(InMemoryMessageBus bus) : IReservationSchedules
{
    public const string Queue = "homebuild-scheduled";

    private readonly ConcurrentDictionary<ReservationId, (Guid TenantId, DateTimeOffset At)> schedules = new();

    /// <summary>The Break: deletion fails, as an AWS outage or a missing permission would.</summary>
    public bool FailDeletes { get; set; }

    public bool Exists(ReservationId id) => schedules.ContainsKey(id);

    public DateTimeOffset? At(ReservationId id) => schedules.TryGetValue(id, out var s) ? s.At : null;

    public Task ScheduleExpiryAsync(Guid tenantId, ReservationId reservationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        schedules[reservationId] = (tenantId, at);
        return Task.CompletedTask;
    }

    public Task DeleteExpiryAsync(ReservationId reservationId, CancellationToken cancellationToken)
    {
        if (FailDeletes)
        {
            throw new InvalidOperationException("Schedule deletion failed (test).");
        }

        schedules.TryRemove(reservationId, out _);
        return Task.CompletedTask;
    }

    /// <summary>The schedule fires: its message goes to the queue and the schedule removes itself (ActionAfterCompletion = DELETE).</summary>
    public void Fire(ReservationId id)
    {
        if (schedules.TryRemove(id, out var s))
        {
            bus.Send(Queue, ReservationScheduleNames.Body(s.TenantId, id));
        }
    }
}

/// <summary>Best-effort wrappers: a schedule that can't be created or deleted is logged, never fails the user's request.</summary>
internal sealed partial class ReservationScheduling(IReservationSchedules schedules, ILogger<ReservationScheduling> logger)
{
    public async Task ScheduleExpiryAsync(Guid tenantId, ReservationId id, DateTimeOffset at, CancellationToken cancellationToken)
    {
        try
        {
            await schedules.ScheduleExpiryAsync(tenantId, id, at, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Nightly reconciliation expires a held reservation whose schedule never fired.
            ScheduleFailed(logger, e, id.Value);
        }
    }

    public async Task DeleteExpiryAsync(ReservationId id, CancellationToken cancellationToken)
    {
        try
        {
            await schedules.DeleteExpiryAsync(id, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The expiry handler reads the reservation's state: a schedule that fires anyway changes nothing.
            DeleteFailed(logger, e, id.Value);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Creating the expiry schedule for reservation {ReservationId} failed; nightly reconciliation will expire it")]
    private static partial void ScheduleFailed(ILogger logger, Exception exception, Guid reservationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Deleting the expiry schedule for reservation {ReservationId} failed; if it fires, the handler finds the reservation no longer held")]
    private static partial void DeleteFailed(ILogger logger, Exception exception, Guid reservationId);
}