using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Api.Modules.Catalogue.GetUnit;

internal static class GetUnitEndpoint
{
    public static IEndpointRouteBuilder MapGetUnit(this IEndpointRouteBuilder app)
    {
        app.MapGet("/units/{unitId}", GetUnit)
            .WithName("GetUnit")
            .WithSummary("Get one unit")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .MapToApiVersion(1);
        // v2: the same lookup; only the mapping differs (price as { amount, currency }).
        app.MapGet("/units/{unitId}", GetUnitV2)
            .WithName("GetUnitV2")
            .WithSummary("Get one unit, with price as an object")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .MapToApiVersion(2);
        return app;
    }

    static Results<Ok<UnitResponse>, NotFound> GetUnit(UnitId unitId, ICatalogueRepository repository) =>
        repository.FindUnit(unitId) is { } unit
            ? TypedResults.Ok(UnitResponse.From(unit))
            : TypedResults.NotFound();

    static Results<Ok<UnitResponseV2>, NotFound> GetUnitV2(UnitId unitId, ICatalogueRepository repository) =>
        repository.FindUnit(unitId) is { } unit
            ? TypedResults.Ok(UnitResponseV2.From(unit))
            : TypedResults.NotFound();
}

internal sealed record UnitResponse(Guid Id, Guid DevelopmentId, int PlotNumber, decimal Price, string Currency, string Status)
{
    public static UnitResponse From(Unit unit) =>
        new(unit.Id.Value, unit.DevelopmentId.Value, unit.PlotNumber, unit.Price.Amount, unit.Price.Currency, unit.Status.ToString());
}

internal sealed record PriceResponse(decimal Amount, string Currency);

internal sealed record UnitResponseV2(Guid Id, Guid DevelopmentId, int PlotNumber, PriceResponse Price, string Status)
{
    public static UnitResponseV2 From(Unit unit) =>
        new(unit.Id.Value, unit.DevelopmentId.Value, unit.PlotNumber, new PriceResponse(unit.Price.Amount, unit.Price.Currency), unit.Status.ToString());
}
