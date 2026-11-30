using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales.GetMyProgress;

/// <summary>C5 Lab 6: the signed-in buyer's homes and simplified progress. A buyer DTO: no internal fields.</summary>
internal static class GetMyProgressEndpoint
{
    public static IEndpointRouteBuilder MapGetMyProgress(this IEndpointRouteBuilder app)
    {
        app.MapGet("/me/progress", GetMyProgress)
            .WithName("GetMyProgressV2")
            .WithSummary("The signed-in buyer's reservations and simplified build progress")
            .RequireAuthorization(Policies.CanReadOwnProgress)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Ok<List<BuyerHome>>> GetMyProgress(ClaimsPrincipal user, SalesDbContext db, MilestoneReadModel milestones, CancellationToken cancellationToken)
    {
        if (ReservationOperations.BuyerOf(user) is not { } buyer)
        {
            return TypedResults.Ok(new List<BuyerHome>());
        }

        var reservations = await db.Reservations.AsNoTracking().Where(r => r.BuyerId == buyer).OrderByDescending(r => r.ReservedAt).ToListAsync(cancellationToken);
        var unitIds = reservations.Select(r => r.UnitId).Distinct().ToList();
        var plots = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.PlotNumber, cancellationToken);
        return TypedResults.Ok(reservations.Select(r => new BuyerHome(
            r.Id.Value, plots.GetValueOrDefault(r.UnitId), r.State.GetType().Name, r.ExpiresAt,
            milestones.BuyerSummary(r.UnitId), milestones.BuyerPercent(r.UnitId), [])).ToList());
    }
}

/// <summary>What a buyer sees: their reservation, a plain-words stage and a rough percentage, and their documents.</summary>
internal sealed record BuyerHome(Guid ReservationId, int PlotNumber, string ReservationState, DateTimeOffset HoldExpiresAt, string Progress, int PercentComplete, IReadOnlyList<string> Documents);
