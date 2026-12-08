using System.ComponentModel.DataAnnotations;

using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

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

    static async Task<Results<NoContent, NotFound>> EditUnit(UnitId unitId, EditUnitRequest request, CatalogueDbContext db, IUnitPrices salesPrices, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        // C7 Lab 6: record the price history (C3's unit_prices) when the price changes, in the same transaction as the edit.
        // C8 Lab 4: under the execution strategy; each attempt starts clean.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var current = await db.Units.Where(u => u.Id == unitId).Select(u => u.Price).SingleOrDefaultAsync(ct);
            if (current is null)
            {
                return (Results<NoContent, NotFound>)TypedResults.NotFound();
            }

            if (current.Amount != request.Price)
            {
                db.UnitPrices.Add(new UnitPrice(Guid.CreateVersion7(), unitId, new Money(request.Price, current.Currency), clock.GetUtcNow()));
                await db.SaveChangesAsync(ct);
            }

            // Catalogue's own copy of the price, then Sales' copy (it computes deposits from its own) in the same transaction.
            var updated = await db.Units.Where(u => u.Id == unitId).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.Price.Amount, request.Price)
                .SetProperty(u => EF.Property<string>(u, "Description"), request.Description), ct);
            await salesPrices.SetPriceAsync(unitId, request.Price, transaction.GetDbTransaction(), ct);
            await transaction.CommitAsync(ct);
            return updated == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
        }, cancellationToken);
    }
}

internal sealed record EditUnitRequest(
    [Range(typeof(decimal), "1", "100000000", ParseLimitsInInvariantCulture = true)] decimal Price,
    [Required, StringLength(2000)] string Description);