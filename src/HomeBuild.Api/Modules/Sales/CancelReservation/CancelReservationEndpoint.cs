using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HomeBuild.Api.Modules.Sales.CancelReservation;

internal static class CancelReservationEndpoint
{
    public static IEndpointRouteBuilder MapCancelReservation(this IEndpointRouteBuilder app)
    {
        app.MapDelete("/reservations/{reservationId}", Cancel);
        return app;
    }

    // DELETE is idempotent: cancelling a cancelled reservation answers 204 again.
    static Results<NoContent, NotFound, Conflict<ProblemDetails>> Cancel(
        ReservationId reservationId, IReservationRepository reservations, ICatalogueQueries catalogue)
    {
        if (reservations.Find(reservationId) is not { } reservation)
        {
            return TypedResults.NotFound();
        }

        if (reservation.State is Cancelled)
        {
            return TypedResults.NoContent();
        }

        return reservation.Cancel(DateTimeOffset.UtcNow) switch
        {
            Transitioned => Released(reservation, catalogue),
            InvalidTransition invalid => TypedResults.Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Reservation cannot be cancelled",
                Detail = invalid.Reason,
            }),
        };
    }

    private static NoContent Released(Reservation reservation, ICatalogueQueries catalogue)
    {
        catalogue.FindUnit(reservation.UnitId)?.Release();
        return TypedResults.NoContent();
    }
}
