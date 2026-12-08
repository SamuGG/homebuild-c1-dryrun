using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>A reservation as other modules see it.</summary>
public sealed record ReservationSummary(Guid Id, string State, DateTimeOffset ReservedAt, DateTimeOffset ExpiresAt);

/// <summary>C8 Lab 1: what Payments needs to take a reservation's deposit.</summary>
public sealed record ReservationForPayment(ReservationId Id, UnitId UnitId, BuyerId BuyerId, Money Deposit, bool IsHeld, DateTimeOffset ExpiresAt);

/// <summary>What other modules may ask Sales about reservations.</summary>
public interface IReservationQueries
{
    Task<ReservationSummary?> LatestReservationAsync(UnitId unitId, CancellationToken cancellationToken);

    /// <summary>C3 Lab 4: the latest reservation of each unit, in one query.</summary>
    Task<IReadOnlyDictionary<UnitId, ReservationSummary>> LatestReservationsAsync(IReadOnlyCollection<UnitId> unitIds, CancellationToken cancellationToken);

    /// <summary>C8 Lab 1: one reservation in the caller's tenant, or null.</summary>
    Task<ReservationForPayment?> FindForPaymentAsync(ReservationId id, CancellationToken cancellationToken);

    /// <summary>C9 Lab 6: the units a buyer has a reservation for, in the caller's tenant (any state: an expiry is news too).</summary>
    Task<IReadOnlyList<UnitId>> UnitsOfBuyerAsync(BuyerId buyerId, CancellationToken cancellationToken);
}

internal sealed class ReservationQueries(SalesDbContext db) : IReservationQueries
{
    public async Task<ReservationSummary?> LatestReservationAsync(UnitId unitId, CancellationToken cancellationToken)
    {
        var latest = await db.Reservations.Where(r => r.UnitId == unitId).OrderByDescending(r => r.ReservedAt).FirstOrDefaultAsync(cancellationToken);
        return latest is null ? null : Summary(latest);
    }

    public async Task<IReadOnlyDictionary<UnitId, ReservationSummary>> LatestReservationsAsync(IReadOnlyCollection<UnitId> unitIds, CancellationToken cancellationToken)
    {
        var latest = await db.Reservations.AsNoTracking()
            .Where(r => unitIds.Contains(r.UnitId))
            .GroupBy(r => r.UnitId)
            .Select(g => g.OrderByDescending(r => r.ReservedAt).First())
            .ToListAsync(cancellationToken);
        return latest.ToDictionary(r => r.UnitId, Summary);
    }

    public async Task<ReservationForPayment?> FindForPaymentAsync(ReservationId id, CancellationToken cancellationToken) =>
        await db.Reservations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken) is { } r
            ? new ReservationForPayment(r.Id, r.UnitId, r.BuyerId, r.Deposit, r.State is Held, r.ExpiresAt)
            : null;

    public async Task<IReadOnlyList<UnitId>> UnitsOfBuyerAsync(BuyerId buyerId, CancellationToken cancellationToken) =>
        await db.Reservations.AsNoTracking().Where(r => r.BuyerId == buyerId).Select(r => r.UnitId).Distinct().ToListAsync(cancellationToken);

    private static ReservationSummary Summary(Reservation r) => new(r.Id.Value, r.State.GetType().Name, r.ReservedAt, r.ExpiresAt);
}