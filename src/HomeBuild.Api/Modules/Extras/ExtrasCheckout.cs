using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;
using HomeBuild.Payments;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace HomeBuild.Api.Modules.Extras;

/// <summary>What a basket operation came to: done, or refused with a reason a buyer can read.</summary>
internal sealed record BasketOutcome(Basket? Basket, string? Refusal)
{
    public static BasketOutcome Ok(Basket basket) => new(basket, null);

    public static BasketOutcome Refused(string reason, Basket? basket = null) => new(basket, reason);
}

/// <summary>What the Checkout endpoint returns: the page to send the buyer to, or why not.</summary>
internal sealed record CheckoutOutcome(Uri? Url, string? Refusal);

/// <summary>What a payment webhook did, for the log and the tests.</summary>
internal enum ExtrasPaymentOutcome
{
    Paid,
    Refunded,
    Duplicate,
    Expired,
    Ignored,
}

/// <summary>
/// C10 Lab 2: the basket's whole life: items added at snapshot prices, Checkout started, the payment webhook (paid or
/// refunded whole), and an expired Checkout page. Every step revalidates against the same <see cref="BasketRules"/>. Each
/// change runs in one transaction under the execution strategy with the basket row locked; Stripe is called only after the
/// commit (C8 Lab 4).
/// </summary>
internal sealed partial class ExtrasCheckout(ExtrasDbContext db, IPaymentGateway gateway, ITenantContext tenant, TimeProvider clock, ILogger<ExtrasCheckout> logger)
{
    public const string Kind = "extras";

    /// <summary>How long a Checkout page for a basket stays open (Stripe's minimum is 30 minutes).</summary>
    public static readonly TimeSpan CheckoutLifetime = TimeSpan.FromHours(1);

    public sealed record Home(Guid ReservationId, Guid UnitId, Guid BuyerId);

    public Task<Basket?> FindAsync(Guid reservationId, CancellationToken cancellationToken) =>
        db.Baskets.AsNoTracking().Include(b => b.Items).Where(b => b.ReservationId == reservationId)
            .OrderBy(b => b.State == BasketState.Paid).ThenByDescending(b => b.CreatedAt).FirstOrDefaultAsync(cancellationToken);

    public Task<BasketOutcome> AddAsync(Home home, Guid extraId, int quantity, CancellationToken cancellationToken) =>
        ChangeAsync(home, create: true, async (basket, ct) =>
        {
            var extras = await ExtrasAsync(basket.DevelopmentId, ct);
            var existing = basket.Items.FirstOrDefault(i => i.ExtraId == extraId);
            // The item being added first, so a refusal names it.
            var wanted = basket.Items.Where(i => i.ExtraId != extraId).Select(i => new BasketRules.Wanted(i.ExtraId, i.Quantity))
                .Prepend(new BasketRules.Wanted(extraId, (existing?.Quantity ?? 0) + quantity)).ToList();
            if (BasketRules.Check(wanted, extras, await LatestAsync(home.UnitId, ct), await BoughtAsync(home.UnitId, ct)) is { } reason)
            {
                return reason;
            }

            if (existing is not null)
            {
                existing.Quantity += quantity; // the snapshot taken when it was first added stands
            }
            else
            {
                var extra = extras[extraId];
                if (basket.Items.Count == 0)
                {
                    basket.Currency = extra.Currency;
                }
                else if (extra.Currency != basket.Currency)
                {
                    return $"{extra.Name} is priced in {extra.Currency}; this basket is in {basket.Currency}.";
                }

                basket.Items.Add(new BasketItem { BasketId = basket.Id, ExtraId = extraId, Name = extra.Name, Quantity = quantity, UnitPrice = extra.Price });
            }

            basket.Notice = null;
            return null;
        }, cancellationToken);

    public Task<BasketOutcome> RemoveAsync(Home home, Guid extraId, CancellationToken cancellationToken) =>
        ChangeAsync(home, create: false, (basket, _) =>
        {
            basket.Items.RemoveAll(i => i.ExtraId == extraId);
            return Task.FromResult<string?>(null);
        }, cancellationToken);

    /// <summary>
    /// Revalidates, moves the basket to Confirming and commits; then creates the Checkout Session. A repeated call while
    /// Confirming returns the same page; if an earlier call failed before Stripe answered, it asks again with the same key.
    /// </summary>
    public async Task<CheckoutOutcome> CheckoutAsync(Home home, Uri webBase, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var started = await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var basket = await LockOpenAsync(home.ReservationId, ct);
            if (basket is null || basket.Items.Count == 0)
            {
                return BasketOutcome.Refused("Your basket is empty.");
            }

            if (basket.State == BasketState.Open)
            {
                var wanted = basket.Items.Select(i => new BasketRules.Wanted(i.ExtraId, i.Quantity)).ToList();
                var reason = BasketRules.Check(wanted, await ExtrasAsync(basket.DevelopmentId, ct), await LatestAsync(basket.UnitId, ct), await BoughtAsync(basket.UnitId, ct));
                if (reason is not null)
                {
                    basket.Notice = reason;
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                    return BasketOutcome.Refused(reason, basket);
                }

                basket.State = BasketState.Confirming;
                basket.CheckoutAttempt++;
                basket.CheckoutExpiresAt = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero) + CheckoutLifetime;
                basket.SessionId = null;
                basket.CheckoutUrl = null;
                basket.Notice = null;
                await db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
            return BasketOutcome.Ok(basket);
        }, cancellationToken);

        if (started.Refusal is not null)
        {
            return new CheckoutOutcome(null, started.Refusal);
        }

        var basket = started.Basket!;
        if (basket.CheckoutUrl is { } existing)
        {
            return new CheckoutOutcome(new Uri(existing), null); // the page already open for this basket
        }

        // Outside any transaction. One line per extra at its snapshot price; the key covers the attempt, so a retry gets
        // the same session and a new attempt (after an expiry or a refund) a new one.
        var session = await gateway.CreateLineItemCheckoutSessionAsync(new LineItemCheckoutRequest(
            Kind, basket.Id.ToString(), TenantOf(), new Dictionary<string, string> { ["basket_id"] = basket.Id.ToString(), ["reservation_id"] = basket.ReservationId.ToString() },
            [.. basket.Items.OrderBy(i => i.Name, StringComparer.Ordinal).Select(i => new CheckoutLine(i.Name, i.Quantity, Minor(i.UnitPrice, basket.Currency)))],
            basket.Currency, new Uri(webBase, $"my-home?basket={basket.Id}&paid=1"), new Uri(webBase, $"my-home?basket={basket.Id}"),
            basket.CheckoutExpiresAt!.Value, $"extras-session:{basket.Id}:{basket.CheckoutAttempt}"), cancellationToken);

        await db.Baskets.Where(b => b.Id == basket.Id && b.CheckoutAttempt == basket.CheckoutAttempt && b.State == BasketState.Confirming)
            .ExecuteUpdateAsync(u => u.SetProperty(b => b.SessionId, session.Id).SetProperty(b => b.CheckoutUrl, session.Url.ToString()), cancellationToken);
        LogCheckoutStarted(logger, basket.Id, session.Id, basket.Items.Count, basket.Total);
        return new CheckoutOutcome(session.Url, null);
    }

    /// <summary>
    /// The payment webhook for a basket. One transaction records the order (keyed by session, so a redelivery records nothing
    /// new) and decides: every item still allowed and the amount the snapshot total → Paid, <c>ExtrasPaid</c> in the outbox;
    /// otherwise the whole payment is refunded and the basket goes back to Open with the reason. False if the refund call
    /// failed: the caller answers 500 and Stripe's redelivery finishes it.
    /// </summary>
    public async Task<(ExtrasPaymentOutcome Outcome, bool Finished)> PaidAsync(Guid basketId, string sessionId, string paymentIntentId,
        long amountMinor, string currency, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var basket = await LockAsync(basketId, ct);
            if (await db.Orders.AnyAsync(o => o.SessionId == sessionId, ct))
            {
                await transaction.CommitAsync(ct);
                return ExtrasPaymentOutcome.Duplicate;
            }

            var reason = basket is null ? "The basket for this payment no longer exists."
                : basket.State != BasketState.Confirming || basket.SessionId != sessionId ? "This payment page was no longer the basket's current one."
                : amountMinor != Minor(basket.Total, basket.Currency) || !string.Equals(currency, basket.Currency, StringComparison.OrdinalIgnoreCase)
                    ? "The amount paid didn't match the basket."
                : BasketRules.Check([.. basket.Items.Select(i => new BasketRules.Wanted(i.ExtraId, i.Quantity))],
                    await ExtrasAsync(basket.DevelopmentId, ct), await LatestAsync(basket.UnitId, ct), await BoughtAsync(basket.UnitId, ct));

            var order = new ExtrasOrder
            {
                SessionId = sessionId,
                BasketId = basketId,
                UnitId = basket?.UnitId ?? Guid.Empty,
                AmountMinor = amountMinor,
                Currency = currency.ToUpperInvariant(),
                PaymentIntentId = paymentIntentId,
                RecordedAt = now,
                Status = reason is null ? OrderStatus.Paid : OrderStatus.RefundPending,
                Reason = reason,
            };
            db.Orders.Add(order);
            if (reason is null)
            {
                // Recorded at the snapshot prices the buyer agreed to and was charged, never the catalogue's current ones.
                order.Lines.AddRange(basket!.Items.Select(i => new OrderLine { SessionId = sessionId, ExtraId = i.ExtraId, Name = i.Name, Quantity = i.Quantity, UnitPrice = i.UnitPrice }));
                basket.State = BasketState.Paid;
                basket.PaidAt = now;
                basket.Notice = null;
                var tenantId = TenantOf();
                db.OutboxMessages.Add(OutboxMessage.Create(MessageTypes.ExtrasPaid, tenantId, new ExtrasPaidMessage(tenantId, basket.UnitId, basket.ReservationId,
                    basket.Id, sessionId, [.. basket.Items.OrderBy(i => i.Name, StringComparer.Ordinal).Select(i => i.Name)], amountMinor, order.Currency, now), now));
            }
            else if (basket is not null && basket.SessionId == sessionId)
            {
                Reopen(basket, $"Your payment was refunded in full: {reason}");
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return reason is null ? ExtrasPaymentOutcome.Paid : ExtrasPaymentOutcome.Refunded;
        }, cancellationToken);

        LogPayment(logger, basketId, sessionId, outcome);
        return (outcome, await FinishRefundAsync(sessionId, cancellationToken));
    }

    /// <summary>An abandoned Checkout page: the basket goes back to Open, if that page is still its current one.</summary>
    public async Task<ExtrasPaymentOutcome> ExpiredAsync(Guid basketId, string sessionId, CancellationToken cancellationToken)
    {
        var reopened = await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var basket = await LockAsync(basketId, ct);
            var current = basket is { State: BasketState.Confirming } && basket.SessionId == sessionId;
            if (current)
            {
                Reopen(basket!, "The payment page expired before you paid. Your basket is still here.");
                await db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
            return current;
        }, cancellationToken);
        return reopened ? ExtrasPaymentOutcome.Expired : ExtrasPaymentOutcome.Ignored;
    }

    /// <summary>C8 Lab 5's refund path: one refund per session (its idempotency key), called after the commit.</summary>
    private async Task<bool> FinishRefundAsync(string sessionId, CancellationToken cancellationToken)
    {
        var pending = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.SessionId == sessionId && o.Status == OrderStatus.RefundPending, cancellationToken);
        if (pending is null)
        {
            return true;
        }

        try
        {
            var refundId = await gateway.RefundAsync(new RefundRequest(sessionId, pending.PaymentIntentId, pending.AmountMinor), cancellationToken);
            await db.Orders.Where(o => o.SessionId == sessionId && o.Status == OrderStatus.RefundPending).ExecuteUpdateAsync(u => u
                .SetProperty(o => o.Status, OrderStatus.Refunded).SetProperty(o => o.RefundId, refundId).SetProperty(o => o.RefundedAt, clock.GetUtcNow()), cancellationToken);
            LogRefunded(logger, sessionId, refundId);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            LogRefundFailed(logger, e, sessionId);
            return false;
        }
    }

    private static void Reopen(Basket basket, string notice)
    {
        basket.State = BasketState.Open;
        basket.SessionId = null;
        basket.CheckoutUrl = null;
        basket.CheckoutExpiresAt = null;
        basket.Notice = notice;
    }

    private async Task<BasketOutcome> ChangeAsync(Home home, bool create, Func<Basket, CancellationToken, Task<string?>> change, CancellationToken cancellationToken)
    {
        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var basket = await LockOpenAsync(home.ReservationId, ct);
                if (basket is null)
                {
                    if (!create)
                    {
                        return BasketOutcome.Refused("Your basket is empty.");
                    }

                    var progress = await db.UnitProgress.AsNoTracking().FirstOrDefaultAsync(p => p.UnitId == home.UnitId, ct);
                    if (progress?.DevelopmentId is not { } development)
                    {
                        return BasketOutcome.Refused("No extras are open for this home yet.");
                    }

                    basket = new Basket
                    {
                        Id = Guid.CreateVersion7(),
                        ReservationId = home.ReservationId,
                        UnitId = home.UnitId,
                        BuyerId = home.BuyerId,
                        DevelopmentId = development,
                        State = BasketState.Open,
                        CreatedAt = clock.GetUtcNow(),
                    };
                    db.Baskets.Add(basket);
                }
                else if (basket.State != BasketState.Open)
                {
                    return BasketOutcome.Refused("Payment for this basket is in progress; it can't change until that finishes.", basket);
                }

                if (await change(basket, ct) is { } reason)
                {
                    return BasketOutcome.Refused(reason, basket);
                }

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return BasketOutcome.Ok(basket);
            }, cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first adds at once both created the reservation's basket: the loser asks the buyer to try again.
            return BasketOutcome.Refused("Your basket changed at the same time; please try again.");
        }
    }

    /// <summary>The reservation's Open or Confirming basket, locked for this transaction.</summary>
    private async Task<Basket?> LockOpenAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        var basket = await db.Baskets.FromSql($"SELECT * FROM extras.baskets WHERE reservation_id = {reservationId} AND state <> 'Paid' FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);
        if (basket is not null)
        {
            await db.Entry(basket).Collection(b => b.Items).LoadAsync(cancellationToken);
        }

        return basket;
    }

    private async Task<Basket?> LockAsync(Guid basketId, CancellationToken cancellationToken)
    {
        var basket = await db.Baskets.FromSql($"SELECT * FROM extras.baskets WHERE id = {basketId} FOR UPDATE").FirstOrDefaultAsync(cancellationToken);
        if (basket is not null)
        {
            await db.Entry(basket).Collection(b => b.Items).LoadAsync(cancellationToken);
        }

        return basket;
    }

    private async Task<Dictionary<Guid, ExtraDefinition>> ExtrasAsync(Guid developmentId, CancellationToken cancellationToken) =>
        await db.Extras.AsNoTracking().Where(e => e.DevelopmentId == developmentId).ToDictionaryAsync(e => e.Id, cancellationToken);

    private async Task<HomeBuild.Domain.Construction.Milestone?> LatestAsync(Guid unitId, CancellationToken cancellationToken) =>
        (await db.UnitProgress.AsNoTracking().FirstOrDefaultAsync(p => p.UnitId == unitId, cancellationToken))?.LatestMilestone;

    /// <summary>What the home has bought: the lines of its paid orders.</summary>
    private async Task<List<BasketRules.Wanted>> BoughtAsync(Guid unitId, CancellationToken cancellationToken) =>
        await db.Orders.AsNoTracking().Where(o => o.UnitId == unitId && o.Status == OrderStatus.Paid).SelectMany(o => o.Lines)
            .Select(l => new BasketRules.Wanted(l.ExtraId, l.Quantity)).ToListAsync(cancellationToken);

    private Guid TenantOf() => tenant.TenantId
        ?? throw new InvalidOperationException("No tenant: a basket is always changed in a tenant's scope.");

    private static long Minor(decimal amount, string currency) =>
        MinorUnits.From(new Money(amount, currency)) ?? throw new InvalidOperationException($"{amount} {currency} can't be charged exactly.");

    [LoggerMessage(Level = LogLevel.Information, Message = "Basket {BasketId}: Checkout Session {SessionId} with {Lines} lines, total {Total}")]
    static partial void LogCheckoutStarted(ILogger logger, Guid basketId, string sessionId, int lines, decimal total);

    [LoggerMessage(Level = LogLevel.Information, Message = "Basket {BasketId}: payment for session {SessionId} {Outcome}")]
    static partial void LogPayment(ILogger logger, Guid basketId, string sessionId, ExtrasPaymentOutcome outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "Extras payment for session {SessionId} refunded: {RefundId}")]
    static partial void LogRefunded(ILogger logger, string sessionId, string refundId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Refund for extras session {SessionId} failed; left pending for the redelivery")]
    static partial void LogRefundFailed(ILogger logger, Exception exception, string sessionId);
}