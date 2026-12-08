using System.Security.Claims;

using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Payments;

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

    static async Task<Ok<List<BuyerHome>>> GetMyProgress(ClaimsPrincipal user, SalesDbContext db, IBuildProgressQueries construction,
        ILatePaymentNotices payments, CancellationToken cancellationToken)
    {
        if (ReservationOperations.BuyerOf(user) is not { } buyer)
        {
            return TypedResults.Ok(new List<BuyerHome>());
        }

        var reservations = await db.Reservations.AsNoTracking().Where(r => r.BuyerId == buyer).OrderByDescending(r => r.ReservedAt).ToListAsync(cancellationToken);
        var unitIds = reservations.Select(r => r.UnitId).Distinct().ToList();
        var plots = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.PlotNumber, cancellationToken);
        // C7 Lab 1: progress comes from Construction (it replaced C5's read model).
        var stages = await construction.StagesAsync(unitIds, cancellationToken);
        // C8 Lab 5: a refunded late deposit is explained on the reservation it was paid for.
        var notices = await payments.ForReservationsAsync(reservations.Select(r => r.Id.Value).ToList(), cancellationToken);
        return TypedResults.Ok(reservations.Select(r => new BuyerHome(
            r.Id.Value, plots.GetValueOrDefault(r.UnitId), r.State.GetType().Name, r.ExpiresAt,
            BuyerWords.Summary(stages.GetValueOrDefault(r.UnitId)), BuyerWords.Percent(stages.GetValueOrDefault(r.UnitId)), [],
            notices.GetValueOrDefault(r.Id.Value))).ToList());
    }
}

/// <summary>What a buyer may see for each stage: plain words, no site detail, and a percentage rounded to quarters.</summary>
internal static class BuyerWords
{
    private static readonly string[] Words = ["Groundwork has started", "The frame is going up", "The roof is on", "Wiring and plumbing are going in",
        "The walls are being plastered", "Finishing inside", "Utilities are being connected", "Ready to hand over"];

    public static string Summary(BuildStage? stage) => Words[stage?.Index ?? 0];

    /// <summary>0–100, rounded to quarters so it can't be read as an exact schedule.</summary>
    public static int Percent(BuildStage? stage) => stage is null ? 0 : (int)(Math.Round(stage.Index * 4.0 / (stage.Count - 1)) * 25);
}

/// <summary>What a buyer sees: their reservation, a plain-words stage and a rough percentage, and their documents.</summary>
internal sealed record BuyerHome(Guid ReservationId, int PlotNumber, string ReservationState, DateTimeOffset HoldExpiresAt, string Progress, int PercentComplete, IReadOnlyList<string> Documents,
    string? PaymentNotice = null);