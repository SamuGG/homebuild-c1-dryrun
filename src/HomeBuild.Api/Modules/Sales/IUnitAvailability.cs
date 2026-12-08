using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>Whether units are available: Sales owns it (C3 Lab 1), Catalogue asks.</summary>
public interface IUnitAvailability
{
    Task<IReadOnlyDictionary<UnitId, UnitStatus>> StatusesAsync(IReadOnlyCollection<UnitId> unitIds, CancellationToken cancellationToken);

    /// <summary>C7 Lab 1: a development's units with their plot numbers and sales status, for Construction's board.</summary>
    Task<IReadOnlyList<SalesUnit>> InDevelopmentAsync(DevelopmentId developmentId, CancellationToken cancellationToken);
}

public sealed record SalesUnit(UnitId UnitId, int PlotNumber, UnitStatus Status);

internal sealed class UnitAvailability(SalesDbContext db) : IUnitAvailability
{
    public async Task<IReadOnlyDictionary<UnitId, UnitStatus>> StatusesAsync(IReadOnlyCollection<UnitId> unitIds, CancellationToken cancellationToken) =>
        await db.Units.Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Status, cancellationToken);

    public async Task<IReadOnlyList<SalesUnit>> InDevelopmentAsync(DevelopmentId developmentId, CancellationToken cancellationToken) =>
        await db.Units.AsNoTracking().Where(u => u.DevelopmentId == developmentId).OrderBy(u => u.PlotNumber)
            .Select(u => new SalesUnit(u.Id, u.PlotNumber, u.Status)).ToListAsync(cancellationToken);
}