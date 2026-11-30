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
            .ProducesProblem(StatusCodes.Status400BadRequest);
        return app;
    }

    static Results<Ok<UnitResponse>, NotFound> GetUnit(UnitId unitId, ICatalogueRepository repository) =>
        repository.FindUnit(unitId) is { } unit
            ? TypedResults.Ok(UnitResponse.From(unit))
            : TypedResults.NotFound();
}

internal sealed record UnitResponse(Guid Id, Guid DevelopmentId, int PlotNumber, decimal Price, string Currency, string Status)
{
    public static UnitResponse From(Unit unit) =>
        new(unit.Id.Value, unit.DevelopmentId.Value, unit.PlotNumber, unit.Price.Amount, unit.Price.Currency, unit.Status.ToString());
}
