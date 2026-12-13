using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>What other modules may ask Construction about sites: a unit's development, and who manages it.</summary>
public interface ISiteQueries
{
    Task<DevelopmentId?> DevelopmentOfAsync(UnitId unitId, CancellationToken cancellationToken);

    /// <summary>True if <paramref name="siteManager"/> (a token's sub) is assigned to the development.</summary>
    Task<bool> ManagesAsync(string siteManager, DevelopmentId developmentId, CancellationToken cancellationToken);
}

internal sealed class SiteQueries(ConstructionDbContext db) : ISiteQueries
{
    public async Task<DevelopmentId?> DevelopmentOfAsync(UnitId unitId, CancellationToken cancellationToken) =>
        await db.BuildProgress.AsNoTracking().Where(b => b.UnitId == unitId).Select(b => (DevelopmentId?)b.DevelopmentId).FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ManagesAsync(string siteManager, DevelopmentId developmentId, CancellationToken cancellationToken) =>
        db.SiteAssignments.AnyAsync(a => a.SiteManager == siteManager && a.DevelopmentId == developmentId, cancellationToken);
}