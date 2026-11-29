using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HomeBuild.Api.Modules.Sales.ReserveUnit;

internal static class ReserveUnitEndpoint
{
    public static IEndpointRouteBuilder MapReserveUnit(this IEndpointRouteBuilder app)
    {
        app.MapPost("/units/{unitId}/reservations", Reserve)
            .WithName("ReserveUnit")
            .WithSummary("Reserve a unit by paying a deposit")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting("reservations");
        return app;
    }

    static Results<Created<ReservationResponse>, NotFound, Conflict<ProblemDetails>, UnprocessableEntity<ProblemDetails>>
        Reserve(UnitId unitId, ReserveRequest request, ICatalogueQueries catalogue, IReservationRepository reservations,
                ReservationPolicy policy, IServiceProvider services, ILoggerFactory loggers, HttpContext http)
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
            Reserved r => Created(logger, reservations, http, r),
            UnitUnavailable u => Conflict(logger, http, u, deposit),
            DepositRejected d => Unprocessable(logger, http, unit, d),
        };
    }

    private static Created<ReservationResponse> Created(ILogger logger, IReservationRepository reservations, HttpContext http, Reserved r)
    {
        reservations.Add(r.Reservation);
        logger.UnitReserved(r.Reservation.UnitId, r.Reservation.Id, r.Reservation.ExpiresAt);
        // C2 Lab 6: Location carries the version the client asked for (/v1/reservations/… or /v2/…).
        var version = http.ApiVersioningFeature.RequestedApiVersion?.MajorVersion ?? 1;
        return TypedResults.Created($"/v{version}/reservations/{r.Reservation.Id}", ReservationResponse.From(r.Reservation));
    }

    private static Conflict<ProblemDetails> Conflict(ILogger logger, HttpContext http, UnitUnavailable u, Money deposit)
    {
        logger.ReservationRejected(u.UnitId, "unit unavailable", deposit.Amount, deposit.Currency);
        return TypedResults.Conflict(ProblemTypes.Create(http, StatusCodes.Status409Conflict, ProblemTypes.UnitUnavailable,
            "Unit unavailable", $"The unit is {u.Status}."));
    }

    private static UnprocessableEntity<ProblemDetails> Unprocessable(ILogger logger, HttpContext http, Unit unit, DepositRejected d)
    {
        logger.ReservationRejected(unit.Id, "deposit rejected", d.Offered.Amount, d.Offered.Currency);
        var problem = ProblemTypes.Create(http, StatusCodes.Status422UnprocessableEntity, ProblemTypes.DepositRejected,
            "Deposit rejected", $"The deposit must be between {d.Minimum.Amount} and {unit.Price.Amount} {unit.Price.Currency}.");
        problem.Extensions["minimum"] = d.Minimum.Amount;
        problem.Extensions["maximum"] = unit.Price.Amount;
        return TypedResults.UnprocessableEntity(problem);
    }
}

internal sealed record ReserveRequest(
    Guid BuyerId,
    [Range(typeof(decimal), "0.01", "1000000", ParseLimitsInInvariantCulture = true)] decimal Deposit,
    [Required, RegularExpression("^[A-Z]{3}$")] string Currency);
