using HomeBuild.Domain;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>
/// C3 Lab 4: expires every held reservation past its expiry, and releases their units, in two set-based statements
/// instead of loading and saving each one. C10 schedules it.
/// </summary>
internal sealed class ReservationExpiry(SalesDbContext db)
{
    public async Task<(int Reservations, int Units)> ExpireStaleAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var expired = await db.Reservations
            .Where(r => EF.Property<string>(r, "Status") == "held" && r.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.State, new Expired(now)), cancellationToken);

        var released = await db.Units
            .Where(u => u.Status == UnitStatus.Reserved
                && !db.Reservations.Any(r => r.UnitId == u.Id && (EF.Property<string>(r, "Status") == "held" || EF.Property<string>(r, "Status") == "confirmed")))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UnitStatus.Available), cancellationToken);

        return (expired, released);
    }
}
