using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue.ListUnits;

internal static class ListUnitsEndpoint
{
    public static IEndpointRouteBuilder MapListUnits(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments/{developmentId}/units", (DevelopmentId developmentId, ICatalogueRepository repository) =>
            repository.ListUnits(developmentId).Select(u =>
                new UnitSummaryResponse(u.Id.Value, u.PlotNumber, u.Price.Amount, u.Price.Currency, u.Status.ToString())));
        return app;
    }
}

internal sealed record UnitSummaryResponse(Guid Id, int PlotNumber, decimal Price, string Currency, string Status);
