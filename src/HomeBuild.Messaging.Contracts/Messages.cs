namespace HomeBuild.Messaging.Contracts;

// What crosses a module or process boundary. Plain values only, never domain types, so a consumer in another
// process (the worker host, the Lambda) can read a message without the publisher's assembly. Every message carries its
// tenant (no token or X-Tenant-Id behind it), and events about an aggregate carry its version (Card 27).

/// <summary>The <c>type</c> message attribute's values: the SNS filter policies route on them (docs/messaging.md).</summary>
public static class MessageTypes
{
    public const string DepositPaid = nameof(DepositPaid);
    public const string MilestoneCompleted = nameof(MilestoneCompleted);
    public const string ContractIssued = nameof(ContractIssued);
    public const string ReservationExpired = nameof(ReservationExpired);
    public const string ExtrasUnlocked = nameof(ExtrasUnlocked);
    public const string ExtrasPaid = nameof(ExtrasPaid);
    public const string HandoverCompleted = nameof(HandoverCompleted);
    public const string SnagReported = nameof(SnagReported);
    public const string SnagAcknowledgementOverdue = nameof(SnagAcknowledgementOverdue); // To the site manager
    public const string SnagVisitTomorrow = nameof(SnagVisitTomorrow); // To the buyer

    // Sent by EventBridge Scheduler to homebuild-scheduled. A schedule's SQS target can't set message attributes,
    // so these carry their type in the body (ScheduledMessage.Type), not in the `type` attribute.
    public const string ReservationExpiryDue = nameof(ReservationExpiryDue);
    public const string ReconciliationDue = nameof(ReconciliationDue);
    public const string CleanupDue = nameof(CleanupDue);
    public const string SnagAcknowledgeDue = nameof(SnagAcknowledgeDue);
    public const string SnagVisitDue = nameof(SnagVisitDue);
}

/// <summary>
/// The body of a scheduled message. Recurring schedules send only the type; a reservation's one-time schedule adds
/// the tenant and the reservation.
/// </summary>
public sealed record ScheduledMessage(string Type, Guid? TenantId = null, Guid? ReservationId = null, Guid? SnagId = null, DateOnly? VisitOn = null);

/// <summary>
/// A snag reminder, written to Aftercare's outbox when its schedule fires and the snag still needs it. Who it is for
/// follows from the type (<see cref="MessageTypes.SnagAcknowledgementOverdue"/>: the site manager; <see cref="MessageTypes.SnagVisitTomorrow"/>:
/// the buyer). No personal data: the notifications function looks people up if it emails.
/// </summary>
public sealed record SnagReminderMessage(Guid TenantId, Guid SnagId, Guid UnitId, Guid DevelopmentId, string Area, DateTimeOffset DueAt, DateOnly? VisitOn = null);

/// <summary>Construction: a milestone completed. <see cref="Version"/> is the build progress's version after the change.</summary>
/// <see cref="DevelopmentId"/> is optional, so messages published before it existed still parse.
public sealed record MilestoneCompletedMessage(Guid TenantId, Guid UnitId, string Milestone, DateTimeOffset CompletedAt, long Version, Guid? DevelopmentId = null);

/// <summary>Payments: a reservation's deposit was paid.</summary>
public sealed record DepositPaidMessage(Guid TenantId, Guid ReservationId, Guid? UnitId, long AmountMinor, string Currency, string PaymentReference, DateTimeOffset PaidAt);

/// <summary>Sales: a held reservation expired.</summary>
public sealed record ReservationExpiredMessage(Guid TenantId, Guid ReservationId, Guid UnitId, DateTimeOffset ExpiredAt);

/// <summary>Contracts (worker host): the contract pack for a reservation is ready at <see cref="DocumentKey"/>.</summary>
public sealed record ContractIssuedMessage(Guid TenantId, Guid ReservationId, Guid UnitId, string DocumentKey, DateTimeOffset IssuedAt);

/// <summary>
/// Extras: these extras just opened for the unit (only the ones that opened with this milestone). Carries the
/// tenant and unit, as every notification does (the notifications function files it under the unit).
/// </summary>
public sealed record ExtrasUnlockedMessage(Guid TenantId, Guid UnitId, Guid DevelopmentId, string Milestone, IReadOnlyList<string> Extras, DateTimeOffset UnlockedAt);

/// <summary>
/// A basket of extras was paid and recorded as an order (one per Checkout Session). Written to Extras' outbox in
/// the webhook's transaction. Carries the tenant and unit, as every notification does.
/// </summary>
public sealed record ExtrasPaidMessage(Guid TenantId, Guid UnitId, Guid ReservationId, Guid BasketId, string SessionId,
    IReadOnlyList<string> Extras, long AmountMinor, string Currency, DateTimeOffset PaidAt);

/// <summary>A home was handed over; its defects period runs until <paramref name="DefectsPeriodEndsOn"/>.</summary>
public sealed record HandoverCompletedMessage(Guid TenantId, Guid UnitId, Guid ReservationId, Guid DevelopmentId, DateTimeOffset HandedOverAt, DateOnly DefectsPeriodEndsOn);

/// <summary>A buyer reported a snag (Draft → Reported). the reminder starts from it.</summary>
public sealed record SnagReportedMessage(Guid TenantId, Guid SnagId, Guid UnitId, Guid DevelopmentId, string Area, string Severity, DateTimeOffset ReportedAt);