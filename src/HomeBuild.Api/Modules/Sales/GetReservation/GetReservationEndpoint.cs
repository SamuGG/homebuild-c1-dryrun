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

    static Results<Ok<ReservationResponse>, NotFound> GetReservation(ReservationId reservationId, IReservationRepository reservations) =>
        reservations.Find(reservationId) is { } r ? TypedResults.Ok(ReservationResponse.From(r)) : TypedResults.NotFound();
}
