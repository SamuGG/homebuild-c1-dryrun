using HomeBuild.Api.Idempotency;
using System.Security.Claims;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Payments;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Modules.Payments.CreateDepositSession;

/// <summary>C8 Lab 1: a Stripe Checkout Session for a held reservation's deposit.</summary>
internal static class CreateDepositSessionEndpoint
{
    /// <summary>Stripe's limits on <c>expires_at</c>: 30 minutes to 24 hours from now.</summary>
    public static readonly TimeSpan MinimumHold = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MaximumSession = TimeSpan.FromHours(24);

    public static IEndpointRouteBuilder MapCreateDepositSession(this IEndpointRouteBuilder app)
    {
        app.MapPost("/reservations/{reservationId}/deposit-session", Create)
            .WithName("CreateDepositSession")
            .WithSummary("Start paying a held reservation's deposit on Stripe's hosted page")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .RequireAuthorization(p => p.RequireRole(Roles.Buyer))
            .RequireIdempotencyKey(); // C8 Lab 3
        return app;
    }

    static async Task<Results<Created<DepositSessionResponse>, NotFound, Conflict<ProblemDetails>, UnprocessableEntity<ProblemDetails>>> Create(
        ReservationId reservationId, ClaimsPrincipal user, IReservationQueries reservations, ITenantContext tenant,
        IPaymentGateway gateway, IOptions<PaymentsOptions> options, TimeProvider clock, CancellationToken cancellationToken)
    {
        var r = await reservations.FindForPaymentAsync(reservationId, cancellationToken);
        if (r is null || ReservationOperations.BuyerOf(user) != r.BuyerId)
        {
            return TypedResults.NotFound();
        }

        var now = clock.GetUtcNow();
        if (!r.IsHeld || r.ExpiresAt - now < MinimumHold)
        {
            return TypedResults.Conflict(new ProblemDetails
            {
                Title = "The reservation can't take a deposit payment",
                Detail = r.IsHeld ? "The hold ends in under 30 minutes." : "Only a held reservation can be paid.",
            });
        }

        if (MinorUnits.From(r.Deposit) is not { } minor)
        {
            return TypedResults.UnprocessableEntity(new ProblemDetails { Title = "The deposit can't be charged exactly in its currency" });
        }

        // C8 Lab 3: the 24-hour cap sits on an hourly grid, so a retry within the hour sends the same expires_at (and key).
        var cap = now + MaximumSession;
        cap = new DateTimeOffset(cap.Year, cap.Month, cap.Day, cap.Hour, 0, 0, TimeSpan.Zero);
        var expiresAt = r.ExpiresAt < cap ? r.ExpiresAt : cap;
        var web = options.Value.WebBaseUrl ?? throw new InvalidOperationException("Payments:WebBaseUrl is not set.");
        var session = await gateway.CreateCheckoutSessionAsync(new CheckoutSessionRequest(
            r.Id, tenant.TenantId!.Value, r.UnitId, minor, r.Deposit.Currency, "Reservation deposit",
            new Uri(web, $"my-home/deposit/{r.Id.Value}/paid"), new Uri(web, $"my-home/deposit/{r.Id.Value}/cancelled"), expiresAt), cancellationToken);
        return TypedResults.Created((string?)null, new DepositSessionResponse(session.Id, session.Url, expiresAt));
    }
}

internal sealed record DepositSessionResponse(string SessionId, Uri Url, DateTimeOffset ExpiresAt);
