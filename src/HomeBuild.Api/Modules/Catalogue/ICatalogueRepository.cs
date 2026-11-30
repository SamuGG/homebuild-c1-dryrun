using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue;

internal interface ICatalogueRepository
{
    IReadOnlyList<Development> ListDevelopments();

    Development? FindDevelopment(DevelopmentId id);

    IReadOnlyList<Unit> ListUnits(DevelopmentId developmentId);

    Unit? FindUnit(UnitId id);
}
