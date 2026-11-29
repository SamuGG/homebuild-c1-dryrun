using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Api.Modules.Catalogue.GetDevelopment;

internal static class GetDevelopmentEndpoint
{
    public static IEndpointRouteBuilder MapGetDevelopment(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments/{developmentId}", GetDevelopment);
        return app;
    }

    static Results<Ok<GetDevelopmentResponse>, NotFound> GetDevelopment(DevelopmentId developmentId, ICatalogueRepository repository) =>
        repository.FindDevelopment(developmentId) is { } d
            ? TypedResults.Ok(new GetDevelopmentResponse(d.Id.Value, d.Name))
            : TypedResults.NotFound();
}

internal sealed record GetDevelopmentResponse(Guid Id, string Name);
