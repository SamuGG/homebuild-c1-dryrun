using HomeBuild.Domain;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HomeBuild.Api.Modules.Sales.CancelReservation;

internal static class CancelReservationEndpoint
{
    public static IEndpointRouteBuilder MapCancelReservation(this IEndpointRouteBuilder app)
    {
        app.MapDelete("/reservations/{reservationId}", Cancel)
            .WithName("CancelReservation")
            .WithSummary("Cancel a reservation (idempotent); buyers only while held")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .RequireAuthorization(Policies.CanReadReservations);
        return app;
    }

    static async Task<Results<NoContent, NotFound, ForbidHttpResult, Conflict<ProblemDetails>>> Cancel(
        ReservationId reservationId, SalesDbContext db, ReservationScheduling schedules, IAuthorizationService authorization, HttpContext http, CancellationToken cancellationToken)
    {
        // C4 Lab 4: not found and not yours look the same (404).
        if (await db.Reservations.FindAsync([reservationId], cancellationToken) is not { } reservation
            || !(await authorization.AuthorizeAsync(http.User, reservation, ReservationOperations.Cancel)).Succeeded)
        {
            return TypedResults.NotFound();
        }

        // Buyers may cancel only before the deposit (Held); staff may also cancel a confirmed reservation.
        if (reservation.State is Confirmed && !(http.User.IsInRole(Roles.SalesAgent) || http.User.IsInRole(Roles.Admin)))
        {
            return TypedResults.Forbid();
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
        await schedules.DeleteExpiryAsync(reservationId, cancellationToken); // C9 Lab 5: after the commit, best-effort
        return TypedResults.NoContent();
    }
}