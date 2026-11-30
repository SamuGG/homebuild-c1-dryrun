using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HomeBuild.Api.Modules.Sales.CancelReservation;

internal static class CancelReservationEndpoint
{
    public static IEndpointRouteBuilder MapCancelReservation(this IEndpointRouteBuilder app)
    {
        app.MapDelete("/reservations/{reservationId}", Cancel)
            .WithName("CancelReservation")
            .WithSummary("Cancel a held reservation (idempotent)")
            .ProducesProblem(StatusCodes.Status400BadRequest);
        return app;
    }

    static async Task<Results<NoContent, NotFound, Conflict<ProblemDetails>>> Cancel(
        ReservationId reservationId, SalesDbContext db, HttpContext http, CancellationToken cancellationToken)
    {
        if (await db.Reservations.FindAsync([reservationId], cancellationToken) is not { } reservation)
        {
            return TypedResults.NotFound();
        }

        // Cancel from Cancelled returns InvalidTransition, so an already cancelled reservation answers 204 here.
        if (reservation.State is Cancelled)
        {
            return TypedResults.NoContent();
        }

        switch (reservation.Cancel(DateTimeOffset.UtcNow))
        {
            case { Value: InvalidTransition invalid }:
                return TypedResults.Conflict(ProblemTypes.Create(http, 409, ProblemTypes.ReservationNotCancellable, "Reservation cannot be cancelled", invalid.Reason));
        }

        (await db.Units.FindAsync([reservation.UnitId], cancellationToken))?.Release();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }
}
