using System.Security.Claims;

using HomeBuild.Domain;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Api.Modules.Sales.GetReservation;

internal static class GetReservationEndpoint
{
    public static IEndpointRouteBuilder MapGetReservation(this IEndpointRouteBuilder app)
    {
        app.MapGet("/reservations/{reservationId}", GetReservation)
            .WithName("GetReservation")
            .WithSummary("Get one reservation")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .RequireAuthorization(Policies.CanReadReservations);
        return app;
    }

    // C4 Lab 4: after loading, the ownership check; a buyer who fails it gets 404, so IDs can't be probed.
    static async Task<Results<Ok<ReservationResponse>, NotFound>> GetReservation(
        ReservationId reservationId, SalesDbContext db, IAuthorizationService authorization, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        await db.Reservations.FindAsync([reservationId], cancellationToken) is { } r
            && (await authorization.AuthorizeAsync(user, r, ReservationOperations.Read)).Succeeded
            ? TypedResults.Ok(ReservationResponse.From(r))
            : TypedResults.NotFound();
}