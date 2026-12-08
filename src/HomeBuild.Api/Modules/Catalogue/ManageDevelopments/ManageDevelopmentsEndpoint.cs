using System.ComponentModel.DataAnnotations;

using HomeBuild.Domain;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Catalogue.ManageDevelopments;

/// <summary>C4 Lab 4: create and edit developments (admin only).</summary>
internal static class ManageDevelopmentsEndpoint
{
    public static IEndpointRouteBuilder MapManageDevelopments(this IEndpointRouteBuilder app)
    {
        app.MapPost("/developments", Create)
            .WithName("CreateDevelopment")
            .WithSummary("Create a development")
            .ProducesValidationProblem()
            .RequireAuthorization(Policies.CanManageCatalogue);
        app.MapPut("/developments/{developmentId}", Update)
            .WithName("UpdateDevelopment")
            .WithSummary("Edit a development")
            .ProducesValidationProblem()
            .RequireAuthorization(Policies.CanManageCatalogue);
        return app;
    }

    static async Task<Created<DevelopmentWritten>> Create(DevelopmentRequest request, CatalogueDbContext db, HttpContext http, CancellationToken cancellationToken)
    {
        var development = new Development(DevelopmentId.New(), request.Name, request.DepositStrategy);
        db.Developments.Add(development);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/v{http.ApiVersioningFeature.RequestedApiVersion?.MajorVersion}/developments/{development.Id.Value}",
            new DevelopmentWritten(development.Id.Value, development.Name, development.DepositStrategy));
    }

    static async Task<Results<NoContent, NotFound>> Update(DevelopmentId developmentId, DevelopmentRequest request, CatalogueDbContext db, CancellationToken cancellationToken)
    {
        // Development is a positional record, so update the row rather than the tracked instance.
        var updated = await db.Developments.Where(d => d.Id == developmentId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Name, request.Name).SetProperty(d => d.DepositStrategy, request.DepositStrategy), cancellationToken);
        return updated == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
    }
}

internal sealed record DevelopmentRequest(
    [Required, StringLength(200, MinimumLength = 1)] string Name,
    [Required, RegularExpression("^(fixed|percentage)$")] string DepositStrategy);

internal sealed record DevelopmentWritten(Guid Id, string Name, string DepositStrategy);