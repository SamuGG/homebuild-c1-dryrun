using HomeBuild.Domain;

using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Api.Modules.Catalogue.GetDevelopment;

internal static class GetDevelopmentEndpoint
{
    public static IEndpointRouteBuilder MapGetDevelopment(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments/{developmentId}", GetDevelopment)
            .WithName("GetDevelopment")
            .WithSummary("Get one development")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .AllowAnonymous(); // C4 Lab 3: public catalogue read
        return app;
    }

    static async Task<Results<Ok<GetDevelopmentResponse>, NotFound>> GetDevelopment(DevelopmentId developmentId, CatalogueDbContext db, CancellationToken cancellationToken) =>
        await db.Developments.FindAsync([developmentId], cancellationToken) is { } d
            ? TypedResults.Ok(new GetDevelopmentResponse(d.Id.Value, d.Name))
            : TypedResults.NotFound();
}

internal sealed record GetDevelopmentResponse(Guid Id, string Name);