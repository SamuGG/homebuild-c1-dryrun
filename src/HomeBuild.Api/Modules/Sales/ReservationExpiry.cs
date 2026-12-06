using HomeBuild.Domain;
using HomeBuild.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>
/// C3 Lab 4: expires every held reservation past its expiry, and releases their units, set-based. C9 Lab 2: the expiry is
/// one <c>UPDATE … RETURNING</c> that writes a <c>ReservationExpired</c> outbox row per reservation in the same statement, so
/// every expiry is reported and nothing else is. Lab 5 replaces this sweep with a schedule per reservation.
/// </summary>
internal sealed class ReservationExpiry(SalesDbContext db)
{
    public async Task<(int Reservations, int Units)> ExpireStaleAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var state = $"Expired|{now:O}"; // StateCodec's format for Expired
        // One statement, so one transaction: the reservations and their outbox rows commit together or not at all.
        var expired = await db.Database.ExecuteSqlAsync($"""
            WITH expired AS (
                UPDATE sales.reservations SET state = {state}
                WHERE status = 'held' AND expires_at <= {now}
                RETURNING id, unit_id, tenant_id
            )
            INSERT INTO sales.outbox_messages (id, type, payload, tenant_id, occurred_at, attempts)
            SELECT uuidv7(), {MessageTypes.ReservationExpired},
                   jsonb_build_object('tenantId', tenant_id, 'reservationId', id, 'unitId', unit_id, 'expiredAt', {now}::timestamptz),
                   tenant_id, {now}, 0
            FROM expired
            """, cancellationToken);

        var released = await db.Units
            .Where(u => u.Status == UnitStatus.Reserved
                && !db.Reservations.Any(r => r.UnitId == u.Id && (EF.Property<string>(r, "Status") == "held" || EF.Property<string>(r, "Status") == "confirmed")))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UnitStatus.Available), cancellationToken);

        return (expired, released);
    }
}
