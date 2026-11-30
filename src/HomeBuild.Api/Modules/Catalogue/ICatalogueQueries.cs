using HomeBuild.Domain;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>What other modules may ask Catalogue.</summary>
public interface ICatalogueQueries
{
    /// <summary>The key of the development's minimum-deposit strategy ("fixed" or "percentage").</summary>
    Task<string> FindDepositStrategyAsync(DevelopmentId id, CancellationToken cancellationToken);
}

internal sealed class CatalogueQueries(CatalogueDbContext db) : ICatalogueQueries
{
    public async Task<string> FindDepositStrategyAsync(DevelopmentId id, CancellationToken cancellationToken) =>
        await db.Developments.Where(d => d.Id == id).Select(d => d.DepositStrategy).SingleOrDefaultAsync(cancellationToken)
        ?? throw new InvalidOperationException($"No development {id}.");
}
