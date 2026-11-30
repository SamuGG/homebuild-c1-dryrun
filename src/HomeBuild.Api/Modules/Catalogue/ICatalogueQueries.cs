using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>What other modules may ask Catalogue. Until C3 splits the model, it returns the domain <see cref="Unit"/>.</summary>
public interface ICatalogueQueries
{
    Unit? FindUnit(UnitId id);
}

internal sealed class CatalogueQueries(ICatalogueRepository repository) : ICatalogueQueries
{
    public Unit? FindUnit(UnitId id) => repository.FindUnit(id);
}
