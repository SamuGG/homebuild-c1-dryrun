using HomeBuild.Domain;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>Whether units are available: Sales owns it (C3 Lab 1), Catalogue asks.</summary>
public interface IUnitAvailability
{
    Task<IReadOnlyDictionary<UnitId, UnitStatus>> StatusesAsync(IReadOnlyCollection<UnitId> unitIds, CancellationToken cancellationToken);
}

internal sealed class UnitAvailability(SalesDbContext db) : IUnitAvailability
{
    public async Task<IReadOnlyDictionary<UnitId, UnitStatus>> StatusesAsync(IReadOnlyCollection<UnitId> unitIds, CancellationToken cancellationToken) =>
        await db.Units.Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Status, cancellationToken);
}
