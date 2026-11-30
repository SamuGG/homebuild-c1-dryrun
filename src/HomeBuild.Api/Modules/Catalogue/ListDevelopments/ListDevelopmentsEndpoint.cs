using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Catalogue.ListDevelopments;

internal static class ListDevelopmentsEndpoint
{
    public static IEndpointRouteBuilder MapListDevelopments(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments", ListDevelopments)
            .WithName("ListDevelopments")
            .WithSummary("List developments, a page at a time")
            .AllowAnonymous(); // C4 Lab 3: public catalogue read
        return app;
    }

    static async Task<Results<Ok<PagedList<DevelopmentResponse>>, ProblemHttpResult>> ListDevelopments(
        CatalogueDbContext db, CancellationToken cancellationToken, int page = 1, int size = 20)
    {
        if (page < 1 || size is < 1 or > 100)
        {
            return TypedResults.Problem(statusCode: 400, title: "Bad paging", detail: "page must be at least 1, and size between 1 and 100.");
        }

        // C3 Lab 1: from PostgreSQL.
        var total = await db.Developments.CountAsync(cancellationToken);
        var items = await db.Developments.OrderBy(d => d.Id).Skip((page - 1) * size).Take(size)
            .Select(d => new DevelopmentResponse(d.Id.Value, d.Name)).ToListAsync(cancellationToken);
        return TypedResults.Ok(new PagedList<DevelopmentResponse>(items, page, size, total));
    }
}

internal sealed record DevelopmentResponse(Guid Id, string Name);
