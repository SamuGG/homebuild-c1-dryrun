using HomeBuild.Domain;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>How an expiry message ended, from the reservation's current state.</summary>
internal enum ExpiryOutcome
{
    Expired,

    /// <summary>Still held and its hold hasn't ended: the schedule fired early, or the hold was moved later.</summary>
    NotDue,

    /// <summary>Confirmed, cancelled or already expired: the schedule fired late, twice, or after the world moved on.</summary>
    NotHeld,

    NotFound,
}

/// <summary>
/// C9 Lab 5: one reservation's expiry, when its schedule fires (it replaces C3's bulk sweep). The reservation, its unit and
/// <c>ReservationExpired</c> in Sales' outbox commit in one transaction. The handler decides from current state, never from
/// the message: a schedule can fire late, twice, or after the deposit was paid. The caller sets the tenant (row-level security).
/// </summary>
internal sealed class ReservationExpiry(SalesDbContext db)
{
    public async Task<ExpiryOutcome> ExpireAsync(Guid tenantId, ReservationId id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // The row lock orders this against a deposit's confirmation (C8 Lab 5): whichever commits second sees the other's state.
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM sales.reservations WHERE id = {id.Value} FOR UPDATE", ct);
            if (await db.Reservations.FirstOrDefaultAsync(r => r.Id == id, ct) is not { } reservation)
            {
                return ExpiryOutcome.NotFound;
            }

            if (reservation.State is not Held)
            {
                return ExpiryOutcome.NotHeld;
            }

            if (reservation.Expire(now).Value is not Transitioned)
            {
                return ExpiryOutcome.NotDue;
            }

            var unit = await db.Units.FirstOrDefaultAsync(u => u.Id == reservation.UnitId, ct);
            if (unit?.Status == UnitStatus.Reserved)
            {
                unit.Release();
            }

            await db.SaveChangesAsync(ct);
            await OutboxWriter.AddAsync(db, "sales", OutboxMessage.Create(MessageTypes.ReservationExpired, tenantId,
                new ReservationExpiredMessage(tenantId, id.Value, reservation.UnitId.Value, now), now), ct);
            await transaction.CommitAsync(ct);
            return ExpiryOutcome.Expired;
        }, cancellationToken);
    }

    /// <summary>
    /// Nightly reconciliation's safety net: held reservations past their hold end whose schedule never fired (creation failed,
    /// or a schedule was lost). Each goes through <see cref="ExpireAsync"/>, one transaction per reservation.
    /// </summary>
    public async Task<int> ExpireOverdueAsync(Guid tenantId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var overdue = await db.Reservations.AsNoTracking()
            .Where(r => EF.Property<string>(r, "Status") == "held" && r.ExpiresAt <= now)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);
        var expired = 0;
        foreach (var id in overdue)
        {
            if (await ExpireAsync(tenantId, id, now, cancellationToken) == ExpiryOutcome.Expired)
            {
                expired++;
            }
        }

        return expired;
    }
}
