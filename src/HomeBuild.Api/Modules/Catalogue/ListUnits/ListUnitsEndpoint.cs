using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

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

    static Results<Ok<List<UnitSummaryResponse>>, NotFound> ListUnits(
        DevelopmentId developmentId, ICatalogueRepository repository, UnitStatus? status = null)
    {
        if (repository.FindDevelopment(developmentId) is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(repository.ListUnits(developmentId)
            .Where(u => status is null || u.Status == status)
            .Select(u => new UnitSummaryResponse(u.Id.Value, u.PlotNumber, u.Price.Amount, u.Price.Currency, u.Status.ToString()))
            .ToList());
    }
}

internal sealed record UnitSummaryResponse(Guid Id, int PlotNumber, decimal Price, string Currency, string Status);
