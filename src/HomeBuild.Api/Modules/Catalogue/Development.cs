using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue;

internal sealed record Development(DevelopmentId Id, string Name, string DepositStrategy)
{
    // C3 Lab 4: navigations for the Include / AsSplitQuery comparison (Catalogue-internal model only).
    public List<Unit> Units { get; init; } = [];

    public List<UnitPrice> PriceHistory { get; init; } = [];
}
