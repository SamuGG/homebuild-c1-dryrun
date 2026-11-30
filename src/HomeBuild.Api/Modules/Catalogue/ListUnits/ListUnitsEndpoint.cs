using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Catalogue.ListUnits;

internal static class ListUnitsEndpoint
{
    public static IEndpointRouteBuilder MapListUnits(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments/{developmentId}/units", ListUnits)
            .WithName("ListUnits")
            .WithSummary("List a development's units, optionally by status")
            .ProducesProblem(StatusCodes.Status400BadRequest);
        return app;
    }

    static async Task<Results<Ok<List<UnitSummaryResponse>>, NotFound>> ListUnits(
        DevelopmentId developmentId, CatalogueDbContext db, IUnitAvailability availability, CancellationToken cancellationToken, UnitStatus? status = null)
    {
        if (!await db.Developments.AnyAsync(d => d.Id == developmentId, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var units = await db.Units.Where(u => u.DevelopmentId == developmentId).OrderBy(u => u.PlotNumber).ToListAsync(cancellationToken);
        var statuses = await availability.StatusesAsync([.. units.Select(u => u.Id)], cancellationToken);
        return TypedResults.Ok(units
            .Select(u => (Unit: u, Status: statuses.GetValueOrDefault(u.Id)))
            .Where(x => status is null || x.Status == status)
            .Select(x => new UnitSummaryResponse(x.Unit.Id.Value, x.Unit.PlotNumber, x.Unit.Price.Amount, x.Unit.Price.Currency, x.Status.ToString()))
            .ToList());
    }
}

internal sealed record UnitSummaryResponse(Guid Id, int PlotNumber, decimal Price, string Currency, string Status);
