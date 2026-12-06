namespace HomeBuild.Messaging.Contracts;

// C9 Lab 2: what crosses a module or process boundary. Plain values only, never domain types, so a consumer in another
// process (the worker host, the Lambda) can read a message without the publisher's assembly. Every message carries its
// tenant (no token or X-Tenant-Id behind it), and events about an aggregate carry its version (Card 27).

/// <summary>The <c>type</c> message attribute's values: the SNS filter policies route on them (docs/messaging.md).</summary>
public static class MessageTypes
{
    public const string DepositPaid = nameof(DepositPaid);
    public const string MilestoneCompleted = nameof(MilestoneCompleted);
    public const string ContractIssued = nameof(ContractIssued);
    public const string ReservationExpired = nameof(ReservationExpired);
}

/// <summary>Construction: a milestone completed. <see cref="Version"/> is the build progress's version after the change.</summary>
public sealed record MilestoneCompletedMessage(Guid TenantId, Guid UnitId, string Milestone, DateTimeOffset CompletedAt, long Version);

/// <summary>Payments: a reservation's deposit was paid (C8's webhook).</summary>
public sealed record DepositPaidMessage(Guid TenantId, Guid ReservationId, Guid? UnitId, long AmountMinor, string Currency, string PaymentReference, DateTimeOffset PaidAt);

/// <summary>Sales: a held reservation expired.</summary>
public sealed record ReservationExpiredMessage(Guid TenantId, Guid ReservationId, Guid UnitId, DateTimeOffset ExpiredAt);

/// <summary>Contracts (worker host): the contract pack for a reservation is ready at <see cref="DocumentKey"/>.</summary>
public sealed record ContractIssuedMessage(Guid TenantId, Guid ReservationId, Guid UnitId, string DocumentKey, DateTimeOffset IssuedAt);
