using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Catalogue.ListPriceChanges;

/// <summary>C7 Lab 6: a development's units whose price has changed, from the history the edit records. A plain slice.</summary>
internal static class ListPriceChangesEndpoint
{
    public static IEndpointRouteBuilder MapListPriceChanges(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments/{developmentId}/price-changes", List)
            .WithName("ListUnitPriceChanges")
            .WithSummary("Units with price changes, most recent first (admin)")
            .RequireAuthorization(Policies.CanManageCatalogue)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Ok<List<PriceChangeResponse>>> List(DevelopmentId developmentId, CatalogueDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok(await (
            from u in db.Units.AsNoTracking()
            where u.DevelopmentId == developmentId
            join p in db.UnitPrices on u.Id equals p.UnitId into changes
            where changes.Any()
            let last = changes.OrderByDescending(c => c.ChangedAt).First()
            orderby last.ChangedAt descending
            select new PriceChangeResponse(u.Id.Value, u.PlotNumber, u.Price.Amount, u.Price.Currency, changes.Count(), last.ChangedAt))
            .ToListAsync(cancellationToken));
}

internal sealed record PriceChangeResponse(Guid UnitId, int PlotNumber, decimal CurrentPrice, string Currency, int Changes, DateTimeOffset LastChangedAt);
