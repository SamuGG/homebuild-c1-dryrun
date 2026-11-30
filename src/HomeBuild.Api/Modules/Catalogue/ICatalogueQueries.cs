using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>What other modules may ask Catalogue. Until C3 splits the model, it returns the domain <see cref="Unit"/>.</summary>
public interface ICatalogueQueries
{
    Unit? FindUnit(UnitId id);

    /// <summary>The key of the development's minimum-deposit strategy ("fixed" or "percentage").</summary>
    string FindDepositStrategy(DevelopmentId id);
}

internal sealed class CatalogueQueries(ICatalogueRepository repository) : ICatalogueQueries
{
    public Unit? FindUnit(UnitId id) => repository.FindUnit(id);

    public string FindDepositStrategy(DevelopmentId id) =>
        repository.FindDevelopment(id)?.DepositStrategy ?? throw new InvalidOperationException($"No development {id}.");
}
