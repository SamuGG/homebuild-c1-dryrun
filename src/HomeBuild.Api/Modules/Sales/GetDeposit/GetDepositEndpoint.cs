using System.Security.Claims;

using HomeBuild.Domain;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Api.Modules.Sales.GetDeposit;

internal static class GetDepositEndpoint
{
    public static IEndpointRouteBuilder MapGetDeposit(this IEndpointRouteBuilder app)
    {
        app.MapGet("/reservations/{reservationId}/deposit", GetDeposit)
            .WithName("GetDeposit")
            .WithSummary("A reservation's deposit and payments (C8 fills in the payments)")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .RequireAuthorization(Policies.CanReadDeposits);
        return app;
    }

    static async Task<Results<Ok<DepositResponse>, NotFound>> GetDeposit(
        ReservationId reservationId, SalesDbContext db, IAuthorizationService authorization, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        await db.Reservations.FindAsync([reservationId], cancellationToken) is { } r
            && (await authorization.AuthorizeAsync(user, r, ReservationOperations.ReadDeposit)).Succeeded
            ? TypedResults.Ok(new DepositResponse(r.Id.Value, r.Deposit.Amount, r.Deposit.Currency, []))
            : TypedResults.NotFound();
}

internal sealed record DepositResponse(Guid ReservationId, decimal Amount, string Currency, IReadOnlyList<object> Payments);