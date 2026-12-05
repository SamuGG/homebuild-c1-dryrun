using System.Data.Common;
using HomeBuild.Domain;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>C8 Lab 2: how a confirmation ended, from the reservation's current state.</summary>
public enum ConfirmationOutcome
{
    Confirmed,
    AlreadyConfirmed,
    NotHeld,
    NotFound,
}

/// <summary>
/// C8 Lab 2: Sales' published way to confirm a reservation once its deposit is paid. It joins the caller's transaction (both
/// modules share one database; C9's outbox replaces this), so the deposit and the confirmation commit together.
/// </summary>
public interface IReservationConfirmations
{
    Task<ConfirmationOutcome> ConfirmAsync(ReservationId id, DateTimeOffset paidAt, DbTransaction transaction, CancellationToken cancellationToken);
}

internal sealed class ReservationConfirmations(SalesDbContext db) : IReservationConfirmations
{
    public async Task<ConfirmationOutcome> ConfirmAsync(ReservationId id, DateTimeOffset paidAt, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        // C8 Lab 4: the caller may be a retry; a reservation tracked by a failed attempt would look Confirmed already.
        db.ChangeTracker.Clear();
        db.Database.SetDbConnection(transaction.Connection, contextOwnsConnection: false);
        await db.Database.UseTransactionAsync(transaction, cancellationToken);
        var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reservation is null)
        {
            return ConfirmationOutcome.NotFound;
        }

        switch (reservation.State)
        {
            case Confirmed:
                return ConfirmationOutcome.AlreadyConfirmed;
            case not Held:
                return ConfirmationOutcome.NotHeld;
        }

        reservation.Confirm(paidAt);
        await db.SaveChangesAsync(cancellationToken);
        return ConfirmationOutcome.Confirmed;
    }
}
