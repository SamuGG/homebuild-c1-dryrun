using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue.GetDevelopment;

internal static class GetDevelopmentEndpoint
{
    public static IEndpointRouteBuilder MapGetDevelopment(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments/{developmentId}", (DevelopmentId developmentId, ICatalogueRepository repository) =>
            repository.FindDevelopment(developmentId) is { } d ? new GetDevelopmentResponse(d.Id.Value, d.Name) : null);
        return app;
    }
}

internal sealed record GetDevelopmentResponse(Guid Id, string Name);
