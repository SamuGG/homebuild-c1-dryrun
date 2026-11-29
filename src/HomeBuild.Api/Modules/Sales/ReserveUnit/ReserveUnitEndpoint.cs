using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HomeBuild.Api.Modules.Sales.ReserveUnit;

internal static class ReserveUnitEndpoint
{
    public static IEndpointRouteBuilder MapReserveUnit(this IEndpointRouteBuilder app)
    {
        app.MapPost("/units/{unitId}/reservations", Reserve);
        return app;
    }

    static Results<Created<ReservationResponse>, NotFound, Conflict<ProblemDetails>, UnprocessableEntity<ProblemDetails>>
        Reserve(UnitId unitId, ReserveRequest request, ICatalogueQueries catalogue, IReservationRepository reservations,
                ReservationPolicy policy, IServiceProvider services, ILoggerFactory loggers)
    {
        var logger = loggers.CreateLogger("HomeBuild.Api.Reservations");
        var deposit = new Money(request.Deposit, request.Currency);
        if (catalogue.FindUnit(unitId) is not { } unit)
        {
            return TypedResults.NotFound();
        }

        // The key comes from data, so it can't be an attribute's compile-time constant ([FromKeyedServices]).
        var strategyKey = catalogue.FindDepositStrategy(unit.DevelopmentId) ?? "fixed";
        var strategy = services.GetRequiredKeyedService<IMinimumDepositStrategy>(strategyKey);
        var unitPolicy = policy with { MinimumDeposit = strategy.MinimumFor(unit, policy) };

        return unit.Reserve(new BuyerId(request.BuyerId), deposit, unitPolicy, DateTimeOffset.UtcNow) switch
        {
            Reserved r => Created(logger, reservations, r),
            UnitUnavailable u => Conflict(logger, u, deposit),
            DepositRejected d => Unprocessable(logger, unit, d),
        };
    }

    private static Created<ReservationResponse> Created(ILogger logger, IReservationRepository reservations, Reserved r)
    {
        reservations.Add(r.Reservation);
        logger.UnitReserved(r.Reservation.UnitId, r.Reservation.Id, r.Reservation.ExpiresAt);
        return TypedResults.Created($"/reservations/{r.Reservation.Id}", ReservationResponse.From(r.Reservation));
    }

    private static Conflict<ProblemDetails> Conflict(ILogger logger, UnitUnavailable u, Money deposit)
    {
        logger.ReservationRejected(u.UnitId, "unit unavailable", deposit.Amount, deposit.Currency);
        return TypedResults.Conflict(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Unit unavailable",
            Detail = $"The unit is {u.Status}.",
        });
    }

    private static UnprocessableEntity<ProblemDetails> Unprocessable(ILogger logger, Unit unit, DepositRejected d)
    {
        logger.ReservationRejected(unit.Id, "deposit rejected", d.Offered.Amount, d.Offered.Currency);
        return TypedResults.UnprocessableEntity(new ProblemDetails
        {
            Status = StatusCodes.Status422UnprocessableEntity,
            Title = "Deposit rejected",
            Detail = $"The deposit must be between {d.Minimum.Amount} and {unit.Price.Amount} {unit.Price.Currency}.",
            Extensions = { ["minimum"] = d.Minimum.Amount, ["maximum"] = unit.Price.Amount },
        });
    }
}

internal sealed record ReserveRequest(Guid BuyerId, decimal Deposit, string Currency);
