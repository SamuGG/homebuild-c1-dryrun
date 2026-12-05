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
}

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

    /// <summary>Records a session's outcome once: a paid session stays paid whatever arrives later.</summary>
    public async Task<DepositStatus> RecordAsync(string sessionId, ReservationId reservationId, long amountMinor, string currency,
        DepositStatus status, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var existing = await db.Deposits.FirstOrDefaultAsync(d => d.SessionId == sessionId, cancellationToken);
        if (existing is not null)
        {
            if (status == DepositStatus.Paid && existing.Status != nameof(DepositStatus.Paid))
            {
                existing.Status = nameof(DepositStatus.Paid);
                await db.SaveChangesAsync(cancellationToken);
            }

            return Enum.Parse<DepositStatus>(existing.Status);
        }

        db.Deposits.Add(new DepositRow
        {
            SessionId = sessionId, ReservationId = reservationId.Value, AmountMinor = amountMinor, Currency = currency,
            Status = status.ToString(), RecordedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        return status;
    }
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
            paid.Amount.Currency.ToLowerInvariant(), DepositStatus.Paid, paid.PaidAt, cancellationToken);
    }
}
