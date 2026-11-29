using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Api.Modules.Catalogue.ListDevelopments;

internal static class ListDevelopmentsEndpoint
{
    public static IEndpointRouteBuilder MapListDevelopments(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments", ListDevelopments)
            .WithName("ListDevelopments")
            .WithSummary("List developments, a page at a time");
        return app;
    }

    static Results<Ok<PagedList<DevelopmentResponse>>, ProblemHttpResult> ListDevelopments(
        ICatalogueRepository repository, int page = 1, int size = 20)
    {
        if (page < 1 || size is < 1 or > 100)
        {
            return TypedResults.Problem(statusCode: 400, title: "Bad paging",
                detail: "page must be at least 1, and size between 1 and 100.");
        }

        var all = repository.ListDevelopments();
        var items = all.Skip((page - 1) * size).Take(size).Select(d => new DevelopmentResponse(d.Id.Value, d.Name)).ToList();
        return TypedResults.Ok(new PagedList<DevelopmentResponse>(items, page, size, all.Count));
    }
}

internal sealed record DevelopmentResponse(Guid Id, string Name);
