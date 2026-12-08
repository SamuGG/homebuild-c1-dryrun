using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace HomeBuild.Payments.Infrastructure;

/// <summary>C7 Lab 6: the EF Core adapter for <see cref="IPaymentStore"/>.</summary>
internal sealed class EfPaymentStore(PaymentsDbContext db) : IPaymentStore
{
    public async Task<bool> TryRecordDueAsync(StagePaymentDue due, CancellationToken cancellationToken)
    {
        if (await db.StagePayments.AnyAsync(p => p.UnitId == due.UnitId && p.Milestone == due.Milestone, cancellationToken))
        {
            return false;
        }

        var row = new StagePaymentRow { UnitId = due.UnitId, Milestone = due.Milestone, Amount = due.Amount.Amount, Currency = due.Amount.Currency, DueFrom = due.DueFrom };
        db.StagePayments.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two handlers raced; the primary key kept one.
            db.Entry(row).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<StagePayment?> FindAsync(UnitId unitId, Milestone milestone, CancellationToken cancellationToken) =>
        await db.StagePayments.AsNoTracking().SingleOrDefaultAsync(p => p.UnitId == unitId && p.Milestone == milestone, cancellationToken) is { } row
            ? ToPayment(row)
            : null;

    public async Task MarkPaidAsync(UnitId unitId, Milestone milestone, string paymentReference, DateTimeOffset paidAt, CancellationToken cancellationToken) =>
        await db.StagePayments.Where(p => p.UnitId == unitId && p.Milestone == milestone && p.PaidAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.PaidAt, paidAt).SetProperty(p => p.PaymentReference, paymentReference), cancellationToken);

    public async Task<IReadOnlyList<StagePaymentDue>> UnpaidDueBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        [.. (await db.StagePayments.AsNoTracking().Where(p => p.PaidAt == null && p.DueFrom < cutoff).OrderBy(p => p.DueFrom).ToListAsync(cancellationToken))
            .Select(row => ToPayment(row).Due)];

    internal static StagePayment ToPayment(StagePaymentRow row) =>
        new(new StagePaymentDue(row.UnitId, row.Milestone, new Money(row.Amount, row.Currency), row.DueFrom), row.PaidAt, row.PaymentReference);
}