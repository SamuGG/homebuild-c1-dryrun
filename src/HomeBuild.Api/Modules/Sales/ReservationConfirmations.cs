using System.Data.Common;

using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>How a confirmation ended, from the reservation's current state.</summary>
public enum ConfirmationOutcome
{
    Confirmed,
    AlreadyConfirmed,
    NotHeld,
    NotFound,

    /// <summary>The hold had run out but the unit was still free, so it was re-held and confirmed.</summary>
    Reinstated,

    /// <summary>The hold had run out and the unit is no longer free (another buyer holds it, or it was sold).</summary>
    UnitTaken,
}

/// <summary>
/// Sales' published way to confirm a reservation once its deposit is paid. It joins the caller's transaction (both
/// modules share one database), so the deposit and the confirmation commit together.
/// </summary>
public interface IReservationConfirmations
{
    Task<ConfirmationOutcome> ConfirmAsync(ReservationId id, DateTimeOffset paidAt, DbTransaction transaction, CancellationToken cancellationToken);
}

internal sealed class ReservationConfirmations(SalesDbContext db, RaceWindow window) : IReservationConfirmations
{
    public async Task<ConfirmationOutcome> ConfirmAsync(ReservationId id, DateTimeOffset paidAt, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        // The caller may be a retry; a reservation tracked by a failed attempt would look Confirmed already.
        db.ChangeTracker.Clear();
        db.Database.SetDbConnection(transaction.Connection, contextOwnsConnection: false);
        await db.Database.UseTransactionAsync(transaction, cancellationToken);
        // The row lock is the guard. Two payments for one reservation (two sessions, two instances) queue here,
        // so the second reads Confirmed instead of both reading Held and both "confirming" (a lost update).
        // FromSql can't carry the lock: composed over an entity with a complex property (Deposit) it asks for columns the
        // table names differently (42703). The lock is taken by its own statement; the read after it sees the committed row.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.reservations WHERE id = {id.Value} FOR UPDATE", cancellationToken);
        var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reservation is null)
        {
            return ConfirmationOutcome.NotFound;
        }

        await window.WidenAsync(cancellationToken); // Between reading the reservation and saving it

        switch (reservation.State)
        {
            case Held:
                reservation.Confirm(paidAt);
                await db.SaveChangesAsync(cancellationToken);
                return ConfirmationOutcome.Confirmed;
            case Confirmed:
                return ConfirmationOutcome.AlreadyConfirmed;
            case Expired:
                return await ConfirmLateAsync(reservation, paidAt, cancellationToken);
            default:
                return ConfirmationOutcome.NotHeld;
        }
    }

    /// <summary>
    /// A deposit for an expired hold. The unit row lock orders this against a new reservation of the same unit: if
    /// that one commits first, the unit reads Reserved here; if this one does, the new reservation finds the unit taken (and
    /// the partial unique index on active reservations backs both up).
    /// </summary>
    private async Task<ConfirmationOutcome> ConfirmLateAsync(Reservation reservation, DateTimeOffset paidAt, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.units WHERE id = {reservation.UnitId.Value} FOR UPDATE", cancellationToken);
        var unit = await db.Units.FirstAsync(u => u.Id == reservation.UnitId, cancellationToken);
        if (!unit.Rehold())
        {
            return ConfirmationOutcome.UnitTaken;
        }

        reservation.ConfirmLate(paidAt);
        await db.SaveChangesAsync(cancellationToken);
        return ConfirmationOutcome.Reinstated;
    }
}