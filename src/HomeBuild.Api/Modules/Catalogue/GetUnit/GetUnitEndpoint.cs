using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue.GetUnit;

internal static class GetUnitEndpoint
{
    public static IEndpointRouteBuilder MapGetUnit(this IEndpointRouteBuilder app)
    {
        app.MapGet("/units/{unitId}", (UnitId unitId, ICatalogueRepository repository) =>
            repository.FindUnit(unitId) is { } u
                ? new GetUnitResponse(u.Id.Value, u.DevelopmentId.Value, u.PlotNumber, u.Price.Amount, u.Price.Currency, u.Status.ToString())
                : null);
        return app;
    }
}

internal sealed record GetUnitResponse(Guid Id, Guid DevelopmentId, int PlotNumber, decimal Price, string Currency, string Status);
