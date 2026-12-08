using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace HomeBuild.Payments.Infrastructure;

/// <summary>C8 Lab 2: one row per Checkout Session (the unique key), paid or expired.</summary>
internal sealed class DepositRow
{
    public string SessionId { get; init; } = "";

    public Guid ReservationId { get; init; }

    public long AmountMinor { get; init; }

    public string Currency { get; init; } = "";

    public string Status { get; set; } = "";

    public DateTimeOffset RecordedAt { get; init; }

    /// <summary>C8 Lab 5: what a refund is made against. Null for an expired session (nothing was paid).</summary>
    public string? PaymentIntentId { get; init; }
}

/// <summary>
/// C8 Lab 5: a refund HomeBuild owes, one per session. Written as <see cref="RefundStatus.Pending"/> in the webhook's
/// transaction (the intent), then <see cref="RefundStatus.Succeeded"/> once Stripe has made it (after the commit).
/// </summary>
internal sealed class RefundRow
{
    public string SessionId { get; init; } = "";

    public Guid ReservationId { get; init; }

    public string PaymentIntentId { get; init; } = "";

    public long AmountMinor { get; init; }

    public string Currency { get; init; } = "";

    public string Reason { get; init; } = "";

    public string Status { get; set; } = "";

    public string? StripeRefundId { get; set; }

    public DateTimeOffset RequestedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; set; }
}

public enum RefundStatus
{
    Pending,
    Succeeded,
}

/// <summary>C8 Lab 5: a refund still to make, as the webhook passes it from its transaction to the call after the commit.</summary>
public sealed record PendingRefund(string SessionId, string PaymentIntentId, long AmountMinor);

/// <summary>C8 Lab 5: how recording a session went. <see cref="Recorded"/> is false when the session was already recorded.</summary>
public sealed record DepositOutcome(DepositStatus Status, bool Recorded);

/// <summary>C8 Lab 2: Stripe event IDs already processed. The primary key is the deduplication.</summary>
internal sealed class ProcessedWebhookEventRow
{
    public string EventId { get; init; } = "";

    public string Type { get; init; } = "";

    public DateTimeOffset ProcessedAt { get; init; }
}

public enum DepositStatus
{
    Paid,
    Expired,
}

/// <summary>
/// C8 Lab 2: what the webhook writes, inside the caller's transaction on <see cref="PaymentsDbContext"/>. Every method saves
/// immediately so a unique violation surfaces where it happens.
/// </summary>
public sealed class DepositRecords(PaymentsDbContext db)
{
    /// <summary>Records the event ID; false if it was already processed (a duplicate delivery).</summary>
    public async Task<bool> TryClaimEventAsync(string eventId, string type, DateTimeOffset now, CancellationToken cancellationToken)
    {
        db.ProcessedWebhookEvents.Add(new ProcessedWebhookEventRow { EventId = eventId, Type = type, ProcessedAt = now });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    /// <summary>
    /// Records a session's outcome once: a paid session stays paid whatever arrives later. C8 Lab 5: the primary key decides
    /// between concurrent deliveries for one session (scenario D). INSERT … ON CONFLICT DO NOTHING waits for a concurrent
    /// insert of the same session to commit, then does nothing, so the second delivery sees the first one's row instead of
    /// failing with a unique violation (which aborts the transaction and returned a 500 before).
    /// </summary>
    public async Task<DepositOutcome> RecordAsync(string sessionId, ReservationId reservationId, long amountMinor, string currency,
        DepositStatus status, string? paymentIntentId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var inserted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO payments.deposits (session_id, reservation_id, amount_minor, currency, status, recorded_at, payment_intent_id)
            VALUES ({sessionId}, {reservationId.Value}, {amountMinor}, {currency}, {status.ToString()}, {now}, {paymentIntentId})
            ON CONFLICT (session_id) DO NOTHING
            """, cancellationToken);
        if (inserted == 1)
        {
            return new DepositOutcome(status, Recorded: true);
        }

        var existing = await db.Deposits.FirstAsync(d => d.SessionId == sessionId, cancellationToken);
        if (status == DepositStatus.Paid && existing.Status != nameof(DepositStatus.Paid))
        {
            existing.Status = nameof(DepositStatus.Paid);
            await db.SaveChangesAsync(cancellationToken);
        }

        return new DepositOutcome(Enum.Parse<DepositStatus>(existing.Status), Recorded: false);
    }

    /// <summary>C8 Lab 6: whether the session has a deposit row at all (a replay repairs a missing one).</summary>
    public Task<bool> HasDepositAsync(string sessionId, CancellationToken cancellationToken) =>
        db.Deposits.AnyAsync(d => d.SessionId == sessionId, cancellationToken);

    /// <summary>
    /// C8 Lab 6: whether another session paid for this reservation. A replayed event finds its reservation Confirmed by its
    /// own earlier processing; only a second payment (two checkout tabs, Lab 5) makes that a reason to refund.
    /// </summary>
    public Task<bool> OtherPaidDepositExistsAsync(ReservationId reservationId, string sessionId, CancellationToken cancellationToken) =>
        db.Deposits.AnyAsync(d => d.ReservationId == reservationId.Value && d.SessionId != sessionId && d.Status == nameof(DepositStatus.Paid), cancellationToken);

    /// <summary>C8 Lab 5: the refund intent, written in the webhook's transaction so it commits with the decision.</summary>
    public async Task RecordRefundAsync(string sessionId, ReservationId reservationId, string paymentIntentId, long amountMinor, string currency,
        string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        db.Refunds.Add(new RefundRow
        {
            SessionId = sessionId,
            ReservationId = reservationId.Value,
            PaymentIntentId = paymentIntentId,
            AmountMinor = amountMinor,
            Currency = currency,
            Reason = reason,
            Status = nameof(RefundStatus.Pending),
            RequestedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>C8 Lab 5: the session's refund if it has not been made yet (a first attempt, or one a failed call left).</summary>
    public async Task<PendingRefund?> PendingRefundAsync(string sessionId, CancellationToken cancellationToken) =>
        await db.Refunds.AsNoTracking()
            .Where(r => r.SessionId == sessionId && r.Status == nameof(RefundStatus.Pending))
            .Select(r => new PendingRefund(r.SessionId, r.PaymentIntentId, r.AmountMinor))
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>C8 Lab 5: Stripe made the refund. Run twice (two instances finishing one refund), it changes nothing the second time.</summary>
    public Task MarkRefundedAsync(string sessionId, string stripeRefundId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Refunds.Where(r => r.SessionId == sessionId).ExecuteUpdateAsync(
            u => u.SetProperty(r => r.Status, nameof(RefundStatus.Succeeded)).SetProperty(r => r.StripeRefundId, stripeRefundId).SetProperty(r => r.CompletedAt, now),
            cancellationToken);
}

/// <summary>C8 Lab 5: a late deposit that was refunded, as the buyer is told about it.</summary>
public sealed record RefundNotice(Guid ReservationId, long AmountMinor, string Currency, RefundStatus Status);

/// <summary>C8 Lab 5: reads refunds for the buyer's reservations (RLS keeps them to the tenant).</summary>
public sealed class RefundNotices(PaymentsDbContext db)
{
    public async Task<IReadOnlyList<RefundNotice>> ForReservationsAsync(IReadOnlyCollection<Guid> reservationIds, CancellationToken cancellationToken) =>
        (await db.Refunds.AsNoTracking().Where(r => reservationIds.Contains(r.ReservationId)).ToListAsync(cancellationToken))
            .Select(r => new RefundNotice(r.ReservationId, r.AmountMinor, r.Currency, Enum.Parse<RefundStatus>(r.Status)))
            .ToList();
}

/// <summary>C8 Lab 2: the EF Core ledger replaces C6's in-memory one.</summary>
internal sealed class EfDepositLedger(PaymentsDbContext db) : IDepositLedger
{
    public async Task<DepositPaid?> FindAsync(ReservationId reservationId, CancellationToken cancellationToken)
    {
        var row = await db.Deposits.AsNoTracking()
            .FirstOrDefaultAsync(d => d.ReservationId == reservationId.Value && d.Status == nameof(DepositStatus.Paid), cancellationToken);
        return row is null ? null : new DepositPaid(reservationId, new Money(row.AmountMinor / 100m, row.Currency.ToUpperInvariant()), row.SessionId, row.RecordedAt);
    }

    public async Task RecordAsync(DepositPaid paid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paid);
        await new DepositRecords(db).RecordAsync(paid.PaymentReference, paid.ReservationId, MinorUnits.From(paid.Amount) ?? 0,
            paid.Amount.Currency.ToLowerInvariant(), DepositStatus.Paid, null, paid.PaidAt, cancellationToken);
    }
}