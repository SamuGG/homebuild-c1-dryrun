using System.Data.Common;

using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>
/// C5 Lab 5: Sales keeps its own copy of each unit's price (C3 Lab 1) and computes deposits from it, so Catalogue's price
/// edit updates it here. It joins the caller's transaction, so both copies change together or not at all.
/// </summary>
public interface IUnitPrices
{
    Task SetPriceAsync(UnitId unitId, decimal amount, DbTransaction transaction, CancellationToken cancellationToken);
}

internal sealed class UnitPrices(SalesDbContext db) : IUnitPrices
{
    public async Task SetPriceAsync(UnitId unitId, decimal amount, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        db.ChangeTracker.Clear();
        db.Database.SetDbConnection(transaction.Connection, contextOwnsConnection: false);
        await db.Database.UseTransactionAsync(transaction, cancellationToken);
        await db.Units.Where(u => u.Id == unitId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Price.Amount, amount), cancellationToken);
    }
}