using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Api.Modules.Sales.GetReservation;

internal static class GetReservationEndpoint
{
    public static IEndpointRouteBuilder MapGetReservation(this IEndpointRouteBuilder app)
    {
        app.MapGet("/reservations/{reservationId}", GetReservation)
            .WithName("GetReservation")
            .WithSummary("Get one reservation")
            .ProducesProblem(StatusCodes.Status400BadRequest);
        return app;
    }

    static async Task<Results<Ok<ReservationResponse>, NotFound>> GetReservation(ReservationId reservationId, SalesDbContext db, CancellationToken cancellationToken) =>
        await db.Reservations.FindAsync([reservationId], cancellationToken) is { } r ? TypedResults.Ok(ReservationResponse.From(r)) : TypedResults.NotFound();
}
