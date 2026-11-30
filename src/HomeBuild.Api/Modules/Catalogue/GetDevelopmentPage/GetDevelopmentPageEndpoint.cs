using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Catalogue.GetDevelopmentPage;

/// <summary>C3 Lab 4: the inherited endpoint, as the colleague wrote it.</summary>
internal static class GetDevelopmentPageEndpoint
{
    public static IEndpointRouteBuilder MapGetDevelopmentPage(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments/{id}/page", GetPage)
            .WithName("GetDevelopmentPage")
            .WithSummary("A development's units with their price history and latest reservation")
            .ProducesProblem(StatusCodes.Status400BadRequest);
        return app;
    }

    // C3 Lab 4: one projection for the units and their price history, then one batched call to Sales.
    static async Task<Ok<List<UnitPageItem>>> GetPage(DevelopmentId id, CatalogueDbContext db,
        IReservationQueries sales, CancellationToken ct)
    {
        var units = await db.Units.AsNoTracking()
            .Where(u => u.DevelopmentId == id)
            .OrderBy(u => u.PlotNumber)
            .Select(u => new
            {
                u.Id,
                u.PlotNumber,
                u.Price.Amount,
                u.Price.Currency,
                History = db.UnitPrices.Where(p => p.UnitId == u.Id).OrderBy(p => p.ChangedAt)
                    .Select(p => new PricePoint(p.Price.Amount, p.Price.Currency, p.ChangedAt)).ToList(),
            })
            .ToListAsync(ct);
        var latest = await sales.LatestReservationsAsync([.. units.Select(u => u.Id)], ct);
        return TypedResults.Ok(units
            .Select(u => new UnitPageItem(u.Id.Value, u.PlotNumber, u.Amount, u.Currency, u.History, latest.GetValueOrDefault(u.Id)))
            .ToList());
    }
}

internal sealed record PricePoint(decimal Amount, string Currency, DateTimeOffset ChangedAt);

internal sealed record UnitPageItem(Guid Id, int PlotNumber, decimal Price, string Currency, IReadOnlyList<PricePoint> PriceHistory, ReservationSummary? LatestReservation);
