using System.Security.Claims;

using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Extras;

/// <summary>C10 Lab 1: open extras for a buyer's home; every extra and its window for staff.</summary>
internal static class ExtrasEndpoints
{
    public static IEndpointRouteBuilder MapExtras(this IEndpointRouteBuilder app)
    {
        app.MapGet("/reservations/{reservationId}/extras", OpenForReservation)
            .WithName("GetOpenExtras")
            .WithTags(ExtrasModule.Name)
            .WithSummary("The extras open now for the buyer's reserved home")
            .RequireAuthorization(Policies.CanReadOwnProgress)
            .MapToApiVersion(2);
        app.MapGet("/developments/{developmentId:guid}/extras", ForDevelopment)
            .WithName("GetDevelopmentExtras")
            .WithTags(ExtrasModule.Name)
            .WithSummary("Every extra a development offers, with the milestones that open and close it")
            .RequireAuthorization(Policies.CanViewBoard)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Results<Ok<List<OpenExtra>>, NotFound>> OpenForReservation(ReservationId reservationId, ClaimsPrincipal user,
        IReservationQueries reservations, ExtrasDbContext db, CancellationToken cancellationToken)
    {
        // Ownership first (C4's BOLA): another buyer's reservation is not found, not forbidden.
        var reservation = await reservations.FindForPaymentAsync(reservationId, cancellationToken);
        if (reservation is null || ReservationOperations.BuyerOf(user) != reservation.BuyerId)
        {
            return TypedResults.NotFound();
        }

        var progress = await db.UnitProgress.AsNoTracking().FirstOrDefaultAsync(p => p.UnitId == reservation.UnitId.Value, cancellationToken);
        if (progress?.DevelopmentId is not { } development)
        {
            return TypedResults.Ok(new List<OpenExtra>()); // no milestone seen since Extras arrived: nothing open yet
        }

        var extras = await db.Extras.AsNoTracking().Where(e => e.DevelopmentId == development).OrderBy(e => e.Name).ToListAsync(cancellationToken);
        return TypedResults.Ok(extras.Where(e => ExtrasRules.IsOpen(e, progress.LatestMilestone))
            .Select(e => new OpenExtra(e.Id, e.Name, e.Category, e.Price, e.Currency, e.CloseMilestone.ToString())).ToList());
    }

    static async Task<Ok<List<ExtraWindow>>> ForDevelopment(Guid developmentId, ExtrasDbContext db, CancellationToken cancellationToken) =>
        TypedResults.Ok(await db.Extras.AsNoTracking().Where(e => e.DevelopmentId == developmentId).OrderBy(e => e.UnlockMilestone).ThenBy(e => e.Name)
            .Select(e => new ExtraWindow(e.Id, e.Name, e.Category, e.Price, e.Currency, e.UnlockMilestone.ToString(), e.CloseMilestone.ToString(), e.ConflictGroup, e.MaxQuantity))
            .ToListAsync(cancellationToken));
}

/// <summary>What a buyer sees: the extra, its price, and the milestone that closes it.</summary>
internal sealed record OpenExtra(Guid Id, string Name, string Category, decimal Price, string Currency, string ClosesAt);

internal sealed record ExtraWindow(Guid Id, string Name, string Category, decimal Price, string Currency, string UnlockMilestone, string CloseMilestone, string? ConflictGroup, int MaxQuantity);