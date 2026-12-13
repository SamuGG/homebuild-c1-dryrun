using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue;

internal sealed record Development(DevelopmentId Id, string Name, string DepositStrategy)
{
    /// <summary>The key of the development's stage payment schedule ("percentage" or "fixed").</summary>
    public string StageSchedule { get; init; } = "percentage";

    // Navigations for the Include / AsSplitQuery comparison (Catalogue-internal model only).
    public List<Unit> Units { get; init; } = [];

    public List<UnitPrice> PriceHistory { get; init; } = [];
}