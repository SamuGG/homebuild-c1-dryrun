using System.ComponentModel.DataAnnotations;

using HomeBuild.Api.Idempotency;
using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Domain;
using HomeBuild.ServiceDefaults;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using Npgsql;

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
            .RequireRateLimiting("reservations")
            .RequireAuthorization(Policies.CanReserve)
            .RequireIdempotencyKey();
        return app;
    }

    static async Task<Results<Created<ReservationResponse>, NotFound, Conflict<ProblemDetails>, UnprocessableEntity<ProblemDetails>, ValidationProblem>>
        Reserve(UnitId unitId, ReserveRequest request, SalesDbContext db, ICatalogueQueries catalogue,
                ReservationPolicy policy, ReservationScheduling schedules, HomeBuild.Api.Tenancy.TenantContext tenant, SalesTelemetry telemetry,
                IServiceProvider services, ILoggerFactory loggers, HttpContext http, CancellationToken cancellationToken)
    {
        // A buyer always reserves for their own sub and may not name a buyer; a sales agent must name one.
        var forOthers = http.User.IsInRole(Roles.SalesAgent);
        BuyerId buyer;
        if (forOthers)
        {
            if (request.BuyerId is not { } named || named == Guid.Empty)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["buyerId"] = ["A sales agent must name the buyer."] });
            }

            buyer = new BuyerId(named);
        }
        else
        {
            if (request.BuyerId is not null)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["buyerId"] = ["A buyer reserves for themselves: leave buyerId out."] });
            }

            if (ReservationOperations.BuyerOf(http.User) is not { } self)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["sub"] = ["The token's subject is not a buyer ID."] });
            }

            buyer = self;
        }

        var logger = loggers.CreateLogger("HomeBuild.Api.Reservations");
        var deposit = new Money(request.Deposit, request.Currency);
        using var span = SalesTelemetry.StartReserve(unitId, tenant.TenantId);
        ReserveResult result;
        try
        {
            // Sales reserves against its own copy of the unit (sales.units).
            if (await db.Units.FindAsync([unitId], cancellationToken) is not { } unit)
            {
                span?.SetTag(HomeBuildTelemetry.Outcome, "not_found");
                return TypedResults.NotFound();
            }

            result = await ReserveAsync(unit, buyer, deposit, db, catalogue, policy, services, cancellationToken);
            if (result is Reserved held && tenant.TenantId is { } tenantId)
            {
                // After the commit, never inside it. Best-effort: nightly reconciliation catches a schedule never created.
                await schedules.ScheduleExpiryAsync(tenantId, held.Reservation.Id, held.Reservation.ExpiresAt, cancellationToken);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            span.Fail(e);
            throw;
        }

        telemetry.Reserved(span, result);
        return result switch
        {
            Reserved r => Created(logger, http, unitId, r),
            UnitUnavailable u => Conflict(logger, http, u, deposit),
            DepositRejected d => Unprocessable(logger, http, unitId, d),
        };
    }

    private static async Task<ReserveResult> ReserveAsync(Unit unit, BuyerId buyer, Money deposit, SalesDbContext db, ICatalogueQueries catalogue,
        ReservationPolicy policy, IServiceProvider services, CancellationToken cancellationToken)
    {
        // The key comes from data, so it can't be an attribute's compile-time constant ([FromKeyedServices]).
        var strategy = services.GetRequiredKeyedService<IMinimumDepositStrategy>(await catalogue.FindDepositStrategyAsync(unit.DevelopmentId, cancellationToken));
        var result = unit.Reserve(buyer, deposit, policy with { MinimumDeposit = strategy.MinimumFor(unit, policy) }, DateTimeOffset.UtcNow);
        if (result.Value is Reserved reserved)
        {
            db.Reservations.Add(reserved.Reservation);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (Exception e) when (e is DbUpdateConcurrencyException
                || e is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
            {
                // Someone else reserved it first (xmin changed, or the one-active index refused it).
                result = new UnitUnavailable(unit.Id, UnitStatus.Reserved);
            }
        }

        return result;
    }

    private static Created<ReservationResponse> Created(ILogger logger, HttpContext http, UnitId unitId, Reserved r)
    {
        logger.UnitReserved(unitId, r.Reservation.Id, r.Reservation.ExpiresAt);
        // Location carries the version the client asked for.
        return TypedResults.Created($"/v{http.ApiVersioningFeature.RequestedApiVersion?.MajorVersion}/reservations/{r.Reservation.Id}", ReservationResponse.From(r.Reservation));
    }

    private static Conflict<ProblemDetails> Conflict(ILogger logger, HttpContext http, UnitUnavailable u, Money deposit)
    {
        logger.ReservationRejected(u.UnitId, "unit unavailable", deposit.Amount, deposit.Currency);
        return TypedResults.Conflict(ProblemTypes.Create(http, 409, ProblemTypes.UnitUnavailable, "Unit unavailable", $"The unit is {u.Status}."));
    }

    private static UnprocessableEntity<ProblemDetails> Unprocessable(ILogger logger, HttpContext http, UnitId unitId, DepositRejected d)
    {
        logger.ReservationRejected(unitId, "deposit rejected", d.Offered.Amount, d.Offered.Currency);
        var problem = ProblemTypes.Create(http, 422, ProblemTypes.DepositRejected, "Deposit rejected",
            $"The deposit must be between {d.Minimum.Amount} and {d.Maximum.Amount} {d.Maximum.Currency}.");
        problem.Extensions["minimum"] = d.Minimum.Amount;
        problem.Extensions["maximum"] = d.Maximum.Amount;
        return TypedResults.UnprocessableEntity(problem);
    }
}

internal sealed record ReserveRequest(
    Guid? BuyerId,
    [Range(typeof(decimal), "0.01", "1000000", ParseLimitsInInvariantCulture = true)] decimal Deposit,
    [Required, RegularExpression("^[A-Z]{3}$")] string Currency);