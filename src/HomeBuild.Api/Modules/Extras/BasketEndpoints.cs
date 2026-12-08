using System.Security.Claims;

using HomeBuild.Api.Modules.Payments;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Modules.Extras;

/// <summary>C10 Lab 2: the buyer's basket of extras for a reserved home, and paying for it on Stripe's Checkout page.</summary>
internal static class BasketEndpoints
{
    public static IEndpointRouteBuilder MapBasket(this IEndpointRouteBuilder app)
    {
        var basket = app.MapGroup("/reservations/{reservationId}/basket").WithTags(ExtrasModule.Name)
            .RequireAuthorization(Policies.CanReadOwnProgress).MapToApiVersion(2);
        basket.MapGet("", Get).WithName("GetBasket").WithSummary("The buyer's basket of extras for this home: items at the prices when added, total and state");
        basket.MapPost("/items", Add).WithName("AddToBasket").WithSummary("Add an open extra at today's price").ProducesProblem(StatusCodes.Status409Conflict);
        basket.MapDelete("/items/{extraId:guid}", Remove).WithName("RemoveFromBasket").WithSummary("Take an extra out of an Open basket");
        basket.MapPost("/checkout", Checkout).WithName("CheckoutBasket").WithSummary("Revalidate the basket and open Stripe's Checkout page for it")
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    /// <summary>Ownership first (C4's BOLA): another buyer's reservation is not found. Only a Held or Confirmed home has a basket.</summary>
    static async Task<ExtrasCheckout.Home?> HomeAsync(ReservationId reservationId, ClaimsPrincipal user, IReservationQueries reservations, CancellationToken cancellationToken)
    {
        var r = await reservations.FindForPaymentAsync(reservationId, cancellationToken);
        if (r is null || ReservationOperations.BuyerOf(user) != r.BuyerId)
        {
            return null;
        }

        var latest = await reservations.LatestReservationAsync(r.UnitId, cancellationToken);
        return latest is { State: "Held" or "Confirmed" } && latest.Id == r.Id.Value ? new(r.Id.Value, r.UnitId.Value, r.BuyerId.Value) : null;
    }

    static async Task<Results<Ok<BasketView>, NotFound>> Get(ReservationId reservationId, ClaimsPrincipal user, IReservationQueries reservations,
        ExtrasCheckout baskets, CancellationToken cancellationToken)
    {
        if (await HomeAsync(reservationId, user, reservations, cancellationToken) is not { } home)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(BasketView.From(await baskets.FindAsync(home.ReservationId, cancellationToken)));
    }

    static async Task<Results<Ok<BasketView>, NotFound, Conflict<ProblemDetails>>> Add(ReservationId reservationId, AddToBasket body, ClaimsPrincipal user,
        IReservationQueries reservations, ExtrasCheckout baskets, CancellationToken cancellationToken)
    {
        if (await HomeAsync(reservationId, user, reservations, cancellationToken) is not { } home)
        {
            return TypedResults.NotFound();
        }

        var outcome = await baskets.AddAsync(home, body.ExtraId, body.Quantity ?? 1, cancellationToken);
        return outcome.Refusal is { } reason
            ? TypedResults.Conflict(new ProblemDetails { Title = "That extra can't be added", Detail = reason })
            : TypedResults.Ok(BasketView.From(outcome.Basket));
    }

    static async Task<Results<Ok<BasketView>, NotFound, Conflict<ProblemDetails>>> Remove(ReservationId reservationId, Guid extraId, ClaimsPrincipal user,
        IReservationQueries reservations, ExtrasCheckout baskets, CancellationToken cancellationToken)
    {
        if (await HomeAsync(reservationId, user, reservations, cancellationToken) is not { } home)
        {
            return TypedResults.NotFound();
        }

        var outcome = await baskets.RemoveAsync(home, extraId, cancellationToken);
        return outcome.Refusal is { } reason
            ? TypedResults.Conflict(new ProblemDetails { Title = "The basket can't change now", Detail = reason })
            : TypedResults.Ok(BasketView.From(outcome.Basket));
    }

    static async Task<Results<Ok<CheckoutView>, NotFound, Conflict<ProblemDetails>>> Checkout(ReservationId reservationId, ClaimsPrincipal user,
        IReservationQueries reservations, ExtrasCheckout baskets, IOptions<PaymentsOptions> options, CancellationToken cancellationToken)
    {
        if (await HomeAsync(reservationId, user, reservations, cancellationToken) is not { } home)
        {
            return TypedResults.NotFound();
        }

        var web = options.Value.WebBaseUrl ?? throw new InvalidOperationException("Payments:WebBaseUrl is not set.");
        var outcome = await baskets.CheckoutAsync(home, web, cancellationToken);
        return outcome.Url is { } url
            ? TypedResults.Ok(new CheckoutView(url))
            : TypedResults.Conflict(new ProblemDetails { Title = "The basket can't be paid", Detail = outcome.Refusal });
    }
}

internal sealed record AddToBasket(Guid ExtraId, int? Quantity);

internal sealed record BasketLine(Guid ExtraId, string Name, int Quantity, decimal UnitPrice);

/// <summary>What My Home shows: the state the system has reached (never ahead of it), the lines and the snapshot total.</summary>
internal sealed record BasketView(Guid? Id, string State, string Currency, IReadOnlyList<BasketLine> Items, decimal Total, string? Notice, DateTimeOffset? PaidAt)
{
    public static BasketView From(Basket? b) => b is null
        ? new(null, nameof(BasketState.Open), "GBP", [], 0, null, null)
        : new(b.Id, b.State.ToString(), b.Currency, [.. b.Items.OrderBy(i => i.Name, StringComparer.Ordinal).Select(i => new BasketLine(i.ExtraId, i.Name, i.Quantity, i.UnitPrice))],
            b.Total, b.Notice, b.PaidAt);
}

internal sealed record CheckoutView(Uri Url);