namespace HomeBuild.Api.Modules.Catalogue.ListDevelopments;

internal static class ListDevelopmentsEndpoint
{
    public static IEndpointRouteBuilder MapListDevelopments(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments", (ICatalogueRepository repository) =>
            repository.ListDevelopments().Select(d => new DevelopmentResponse(d.Id.Value, d.Name)));
        return app;
    }
}

internal sealed record DevelopmentResponse(Guid Id, string Name);
