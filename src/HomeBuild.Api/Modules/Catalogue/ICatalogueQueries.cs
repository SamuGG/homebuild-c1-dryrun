using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>What other modules may ask Catalogue.</summary>
public interface ICatalogueQueries
{
    /// <summary>The key of the development's minimum-deposit strategy ("fixed" or "percentage").</summary>
    Task<string> FindDepositStrategyAsync(DevelopmentId id, CancellationToken cancellationToken);

    /// <summary>C7 Lab 3: the key of the development's stage payment schedule ("percentage" or "fixed").</summary>
    Task<string> FindStageScheduleAsync(DevelopmentId id, CancellationToken cancellationToken);

    /// <summary>C7 Lab 5: what Payments needs for stage payments: the unit's price and its development's schedule key.</summary>
    Task<UnitPriceAndSchedule?> FindPriceAndScheduleAsync(UnitId unitId, CancellationToken cancellationToken);
}

public sealed record UnitPriceAndSchedule(Money Price, string StageSchedule);

internal sealed class CatalogueQueries(CatalogueDbContext db) : ICatalogueQueries
{
    public async Task<string> FindDepositStrategyAsync(DevelopmentId id, CancellationToken cancellationToken) =>
        await db.Developments.Where(d => d.Id == id).Select(d => d.DepositStrategy).SingleOrDefaultAsync(cancellationToken)
        ?? throw new InvalidOperationException($"No development {id}.");

    public async Task<UnitPriceAndSchedule?> FindPriceAndScheduleAsync(UnitId unitId, CancellationToken cancellationToken) =>
        await (from u in db.Units
               join d in db.Developments on u.DevelopmentId equals d.Id
               where u.Id == unitId
               select new UnitPriceAndSchedule(u.Price, d.StageSchedule)).SingleOrDefaultAsync(cancellationToken);

    public async Task<string> FindStageScheduleAsync(DevelopmentId id, CancellationToken cancellationToken) =>
        await db.Developments.Where(d => d.Id == id).Select(d => d.StageSchedule).SingleOrDefaultAsync(cancellationToken)
        ?? throw new InvalidOperationException($"No development {id}.");
}