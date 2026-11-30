using System.ComponentModel.DataAnnotations;
using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Catalogue.EditUnit;

/// <summary>C5 Lab 5: admins edit a unit's price and description. Status isn't editable: it follows reservations.</summary>
internal static class EditUnitEndpoint
{
    public static IEndpointRouteBuilder MapEditUnit(this IEndpointRouteBuilder app)
    {
        app.MapPut("/units/{unitId:guid}", EditUnit)
            .WithName("EditUnitV2")
            .WithSummary("Edit a unit's price and description (admin)")
            .ProducesValidationProblem()
            .RequireAuthorization(Policies.CanManageCatalogue)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Results<NoContent, NotFound>> EditUnit(UnitId unitId, EditUnitRequest request, CatalogueDbContext db, CancellationToken cancellationToken)
    {
        // Catalogue's own copy of the price; Sales keeps its copy for deposits (see the dry-run log: not synchronised in C5).
        var updated = await db.Units.Where(u => u.Id == unitId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.Price.Amount, request.Price)
            .SetProperty(u => EF.Property<string>(u, "Description"), request.Description), cancellationToken);
        return updated == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
    }
}

internal sealed record EditUnitRequest(
    [Range(typeof(decimal), "1", "100000000", ParseLimitsInInvariantCulture = true)] decimal Price,
    [Required, StringLength(2000)] string Description);
