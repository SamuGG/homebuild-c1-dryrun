using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Api.Modules.Catalogue.GetUnit;

internal static class GetUnitEndpoint
{
    public static IEndpointRouteBuilder MapGetUnit(this IEndpointRouteBuilder app)
    {
        app.MapGet("/units/{unitId:guid}", GetUnit)
            .WithName("GetUnit")
            .WithSummary("Get one unit")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .AllowAnonymous() // C4 Lab 3: public catalogue read
            .MapToApiVersion(1);
        // v2: the same lookup; only the mapping differs (price as { amount, currency }).
        app.MapGet("/units/{unitId:guid}", GetUnitV2)
            .WithName("GetUnitV2")
            .WithSummary("Get one unit, with price as an object")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .AllowAnonymous() // C4 Lab 3: public catalogue read
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Results<Ok<UnitResponse>, NotFound>> GetUnit(UnitId unitId, CatalogueDbContext db, IUnitAvailability availability, CancellationToken cancellationToken) =>
        await db.Units.FindAsync([unitId], cancellationToken) is { } unit
            ? TypedResults.Ok(UnitResponse.From(unit, await StatusOf(unit, availability, cancellationToken)))
            : TypedResults.NotFound();

    static async Task<Results<Ok<UnitResponseV2>, NotFound>> GetUnitV2(UnitId unitId, CatalogueDbContext db, IUnitAvailability availability, CancellationToken cancellationToken) =>
        await db.Units.FindAsync([unitId], cancellationToken) is { } unit
            ? TypedResults.Ok(UnitResponseV2.From(unit, await StatusOf(unit, availability, cancellationToken)))
            : TypedResults.NotFound();

    // Availability belongs to Sales (C3 Lab 1).
    static async Task<UnitStatus> StatusOf(Unit unit, IUnitAvailability availability, CancellationToken cancellationToken) =>
        (await availability.StatusesAsync([unit.Id], cancellationToken)).GetValueOrDefault(unit.Id);
}

internal sealed record UnitResponse(Guid Id, Guid DevelopmentId, int PlotNumber, decimal Price, string Currency, string Status)
{
    public static UnitResponse From(Unit unit, UnitStatus status) =>
        new(unit.Id.Value, unit.DevelopmentId.Value, unit.PlotNumber, unit.Price.Amount, unit.Price.Currency, status.ToString());
}

internal sealed record PriceResponse(decimal Amount, string Currency);

internal sealed record UnitResponseV2(Guid Id, Guid DevelopmentId, int PlotNumber, PriceResponse Price, string Status)
{
    public static UnitResponseV2 From(Unit unit, UnitStatus status) =>
        new(unit.Id.Value, unit.DevelopmentId.Value, unit.PlotNumber, new PriceResponse(unit.Price.Amount, unit.Price.Currency), status.ToString());
}
