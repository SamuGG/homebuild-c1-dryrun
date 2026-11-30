using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Sales.ReserveUnit;

internal static class ReserveUnitEndpoint
{
    public static IEndpointRouteBuilder MapReserveUnit(this IEndpointRouteBuilder app)
    {
        app.MapPost("/units/{unitId}/reservations", (string unitId, ReserveRequest request, ICatalogueQueries catalogue, ReservationPolicy policy, ILoggerFactory loggers) =>
        {
            var logger = loggers.CreateLogger("HomeBuild.Api.Reservations");
            var deposit = new Money(request.Deposit, request.Currency);
            return !UnitId.TryParse(unitId, out var id) || catalogue.FindUnit(id) is not { } unit
                ? Results.NotFound()
                : unit.Reserve(new BuyerId(request.BuyerId), deposit, policy, DateTimeOffset.UtcNow) switch
                {
                    Reserved r => Created(logger, unit.Id, r),
                    UnitUnavailable u => Conflict(logger, u, deposit),
                    DepositRejected d => Unprocessable(logger, unit.Id, d),
                };
        });
        return app;
    }

    private static IResult Created(ILogger logger, UnitId unitId, Reserved r)
    {
        logger.UnitReserved(unitId, r.Reservation.Id, r.Reservation.ExpiresAt);
        return Results.Created($"/reservations/{r.Reservation.Id}", r.Reservation.Id.Value);
    }

    private static IResult Conflict(ILogger logger, UnitUnavailable u, Money deposit)
    {
        logger.ReservationRejected(u.UnitId, "unit unavailable", deposit.Amount, deposit.Currency);
        return Results.Conflict();
    }

    private static IResult Unprocessable(ILogger logger, UnitId unitId, DepositRejected d)
    {
        logger.ReservationRejected(unitId, "deposit rejected", d.Offered.Amount, d.Offered.Currency);
        return Results.UnprocessableEntity(new { minimum = d.Minimum.Amount });
    }
}

internal sealed record ReserveRequest(Guid BuyerId, decimal Deposit, string Currency);
