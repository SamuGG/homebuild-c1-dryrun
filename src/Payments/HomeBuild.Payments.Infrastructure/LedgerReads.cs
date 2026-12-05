using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Payments.Infrastructure;

/// <summary>C8 Lab 6: a deposit as HomeBuild recorded it, for reconciliation.</summary>
public sealed record LedgerDeposit(string SessionId, Guid ReservationId, long AmountMinor, string Currency, DepositStatus Status, DateTimeOffset RecordedAt, string? PaymentIntentId);

/// <summary>C8 Lab 6: a refund HomeBuild owes or made, for reconciliation.</summary>
public sealed record LedgerRefund(string SessionId, Guid ReservationId, string PaymentIntentId, long AmountMinor, RefundStatus Status, string? StripeRefundId);

/// <summary>
/// C8 Lab 6: read-only views of the deposits and refunds for reconciliation. Row-level security applies: the caller sets the
/// tenant and gets that tenant's rows (the reconciler goes tenant by tenant as <c>homebuild_app</c>, never as the owner).
/// </summary>
public sealed class LedgerReads(PaymentsDbContext db)
{
    /// <summary>Deposits recorded in the window, plus any for the sessions named (Stripe's side of the window).</summary>
    public async Task<IReadOnlyList<LedgerDeposit>> DepositsAsync(DateTimeOffset from, DateTimeOffset to, IReadOnlyCollection<string> sessionIds, CancellationToken cancellationToken) =>
        (await db.Deposits.AsNoTracking()
            .Where(d => (d.RecordedAt >= from && d.RecordedAt < to) || sessionIds.Contains(d.SessionId))
            .ToListAsync(cancellationToken))
        .Select(d => new LedgerDeposit(d.SessionId, d.ReservationId, d.AmountMinor, d.Currency, Enum.Parse<DepositStatus>(d.Status), d.RecordedAt, d.PaymentIntentId))
        .ToList();

    /// <summary>Refunds requested in the window, plus any for the sessions named.</summary>
    public async Task<IReadOnlyList<LedgerRefund>> RefundsAsync(DateTimeOffset from, DateTimeOffset to, IReadOnlyCollection<string> sessionIds, CancellationToken cancellationToken) =>
        (await db.Refunds.AsNoTracking()
            .Where(r => (r.RequestedAt >= from && r.RequestedAt < to) || sessionIds.Contains(r.SessionId))
            .ToListAsync(cancellationToken))
        .Select(r => new LedgerRefund(r.SessionId, r.ReservationId, r.PaymentIntentId, r.AmountMinor, Enum.Parse<RefundStatus>(r.Status), r.StripeRefundId))
        .ToList();
}
