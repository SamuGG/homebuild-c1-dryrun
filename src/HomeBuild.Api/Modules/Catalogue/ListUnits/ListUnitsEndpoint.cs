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
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .AllowAnonymous() // Public catalogue read
            .MapToApiVersion(1);
        // V2 pages by keyset on (price, id) with an opaque cursor; v1 keeps its offset shape.
        app.MapGet("/developments/{developmentId}/units", ListUnitsV2)
            .WithName("ListUnitsV2")
            .WithSummary("List a development's units by price, a page at a time (keyset cursor)")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .AllowAnonymous() // Public catalogue read
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Results<Ok<List<UnitSummaryResponse>>, NotFound>> ListUnits(
        DevelopmentId developmentId, CatalogueDbContext db, IUnitAvailability availability, CancellationToken cancellationToken, UnitStatus? status = null)
    {
        if (!await db.Developments.AnyAsync(d => d.Id == developmentId, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        // Only the columns the answer needs: whole units also load a search vector and the specification, and get tracked (docs/performance.md).
        var units = await db.Units.Where(u => u.DevelopmentId == developmentId).OrderBy(u => u.PlotNumber)
            .Select(u => new { u.Id, u.PlotNumber, u.Price.Amount, u.Price.Currency }).ToListAsync(cancellationToken);
        var statuses = await availability.StatusesAsync([.. units.Select(u => u.Id)], cancellationToken);
        return TypedResults.Ok(units
            .Select(u => (Unit: u, Status: statuses.GetValueOrDefault(u.Id)))
            .Where(x => status is null || x.Status == status)
            .Select(x => new UnitSummaryResponse(x.Unit.Id.Value, x.Unit.PlotNumber, x.Unit.Amount, x.Unit.Currency, x.Status.ToString()))
            .ToList());
    }

    static async Task<Results<Ok<UnitKeysetPage>, NotFound, ProblemHttpResult>> ListUnitsV2(
        DevelopmentId developmentId, CatalogueDbContext db, IUnitAvailability availability, UnitsCursor cursors, CancellationToken cancellationToken, string? after = null, int size = 20)
    {
        size = Math.Clamp(size, 1, 100);
        (decimal Price, UnitId Id)? last = null;
        if (after is not null)
        {
            if (cursors.Read(after) is not { } key)
            {
                return TypedResults.Problem("The cursor is not valid.", statusCode: StatusCodes.Status400BadRequest);
            }

            last = key;
        }
        else if (!await db.Developments.AnyAsync(d => d.Id == developmentId, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var query = db.Units.Where(u => u.DevelopmentId == developmentId);
        if (last is { } l)
        {
            // Row comparison (price, id) > (last.price, last.id); the id tie-breaker stops equal prices being skipped or repeated.
            query = query.Where(u => u.Price.Amount > l.Price || (u.Price.Amount == l.Price && u.Id > l.Id));
        }

        var page = await query.OrderBy(u => u.Price.Amount).ThenBy(u => u.Id).Take(size + 1).ToListAsync(cancellationToken);
        var hasMore = page.Count > size;
        if (hasMore)
        {
            page.RemoveAt(size);
        }

        var statuses = await availability.StatusesAsync([.. page.Select(u => u.Id)], cancellationToken);
        var items = page.Select(u => new UnitSummaryResponseV2(u.Id.Value, u.PlotNumber, new UnitPriceResponse(u.Price.Amount, u.Price.Currency), statuses.GetValueOrDefault(u.Id).ToString())).ToList();
        return TypedResults.Ok(new UnitKeysetPage(items, hasMore ? cursors.Write(page[^1].Price.Amount, page[^1].Id) : null));
    }
}

internal sealed record UnitSummaryResponseV2(Guid Id, int PlotNumber, UnitPriceResponse Price, string Status);

/// <summary>A keyset page: no total count; <c>Next</c> is null on the last page.</summary>
internal sealed record UnitKeysetPage(IReadOnlyList<UnitSummaryResponseV2> Items, string? Next);

internal sealed record UnitSummaryResponse(Guid Id, int PlotNumber, decimal Price, string Currency, string Status);

internal sealed record UnitPriceResponse(decimal Amount, string Currency);