using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>C3 Lab 6: the three queries the slow-query report names, as IQueryables so tests can read their SQL and plans.</summary>
internal static class SlowQueries
{
    /// <summary>Units of one development with one status.</summary>
    public static IQueryable<Unit> UnitsByDevelopmentAndStatus(this SalesDbContext db, DevelopmentId developmentId, UnitStatus status) =>
        db.Units.AsNoTracking().Where(u => u.DevelopmentId == developmentId && u.Status == status).OrderBy(u => u.PlotNumber);

    /// <summary>Held reservations that expire within the next hour.</summary>
    public static IQueryable<Reservation> HeldExpiringWithinAnHour(this SalesDbContext db, DateTimeOffset now) =>
        db.Reservations.AsNoTracking()
            .Where(r => EF.Property<string>(r, "Status") == "held" && r.ExpiresAt >= now && r.ExpiresAt < now.AddHours(1))
            .OrderBy(r => r.ExpiresAt);

    /// <summary>A buyer's reservations, newest first.</summary>
    public static IQueryable<Reservation> BuyerReservations(this SalesDbContext db, BuyerId buyerId) =>
        db.Reservations.AsNoTracking().Where(r => r.BuyerId == buyerId).OrderByDescending(r => r.ReservedAt);
}