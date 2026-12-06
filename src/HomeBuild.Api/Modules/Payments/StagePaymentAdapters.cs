using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using HomeBuild.Payments;

namespace HomeBuild.Api.Modules.Payments;

/// <summary>Payments' port to Catalogue, through Catalogue's public queries.</summary>
internal sealed class CatalogueUnitPricing(ICatalogueQueries catalogue) : IUnitPricing
{
    public async Task<UnitPricing?> FindAsync(UnitId unitId, CancellationToken cancellationToken) =>
        await catalogue.FindPriceAndScheduleAsync(unitId, cancellationToken) is { } found ? new UnitPricing(found.Price, found.StageSchedule) : null;
}

/// <summary>The schedules registered as keyed services (C7 Lab 3).</summary>
internal sealed class KeyedStageSchedules(IServiceProvider services) : IStageSchedules
{
    public IStagePaymentSchedule Named(string key) => services.GetRequiredKeyedService<IStagePaymentSchedule>(key);
}
