using HomeBuild.Domain;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

using NpgsqlTypes;

namespace HomeBuild.Api.Modules.Catalogue.SearchUnits;

internal static class SearchUnitsEndpoint
{
    public static IEndpointRouteBuilder MapSearchUnits(this IEndpointRouteBuilder app)
    {
        app.MapGet("/units/search", SearchUnits)
            .WithName("SearchUnits")
            .WithSummary("Search units by name and description (full text, English stemming)")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .AllowAnonymous() // C4 Lab 3: public catalogue read
            .MapToApiVersion(1);
        return app;
    }

    // websearch_to_tsquery accepts what people type ("oak -garden", "\"quartz worktops\""); ts_rank orders the matches.
    static async Task<Results<Ok<IReadOnlyList<UnitSearchResult>>, ProblemHttpResult>> SearchUnits(string? q, CatalogueDbContext db, CancellationToken cancellationToken, int limit = 20)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return TypedResults.Problem("q is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        limit = Math.Clamp(limit, 1, 100);
        var results = await db.Units
            .Where(u => EF.Property<NpgsqlTsVector>(u, "SearchVector").Matches(EF.Functions.WebSearchToTsQuery("english", q)))
            .OrderByDescending(u => EF.Property<NpgsqlTsVector>(u, "SearchVector").Rank(EF.Functions.WebSearchToTsQuery("english", q)))
            .ThenBy(u => u.Id)
            .Take(limit)
            .Select(u => new UnitSearchResult(u.Id.Value, u.DevelopmentId.Value, u.PlotNumber, EF.Property<string>(u, "Name"), EF.Property<string>(u, "Description")))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok<IReadOnlyList<UnitSearchResult>>(results);
    }
}

internal sealed record UnitSearchResult(Guid Id, Guid DevelopmentId, int PlotNumber, string Name, string Description);