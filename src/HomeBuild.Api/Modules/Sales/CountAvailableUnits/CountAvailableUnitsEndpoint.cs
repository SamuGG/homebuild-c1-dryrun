using HomeBuild.Domain;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales.CountAvailableUnits;

/// <summary>
/// Every development's number of available homes in one call: the web app's list shows only the counts, and reading each
/// development's homes to count them was nearly all of the page's cost (docs/performance.md).
/// </summary>
internal static class CountAvailableUnitsEndpoint
{
    public static IEndpointRouteBuilder MapCountAvailableUnits(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments/available-units", CountAvailableUnits)
            .WithName("CountAvailableUnits")
            .WithSummary("How many homes are available in each development; one with none is left out")
            .AllowAnonymous(); // Public catalogue read
        return app;
    }

    static async Task<Ok<List<AvailableUnitsResponse>>> CountAvailableUnits(SalesDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok(await db.Units.Where(u => u.Status == UnitStatus.Available)
            .GroupBy(u => u.DevelopmentId)
            .Select(g => new AvailableUnitsResponse(g.Key.Value, g.Count()))
            .ToListAsync(cancellationToken));
}

internal sealed record AvailableUnitsResponse(Guid DevelopmentId, int Available);