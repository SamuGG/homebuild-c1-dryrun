using HomeBuild.Domain.Construction;

namespace HomeBuild.Api.Modules.Extras;

/// <summary>C10 Lab 2: Open → Confirming (Checkout page open, or payment not yet confirmed) → Paid.</summary>
internal enum BasketState
{
    Open,
    Confirming,
    Paid,
}

/// <summary>
/// C10 Lab 2: a buyer's basket of extras for one reserved home. Each item keeps the price it had when it was added, and the
/// order total is the sum of those snapshots. One basket per reservation is Open or Confirming at a time.
/// </summary>
internal sealed class Basket
{
    public Guid Id { get; init; }

    public Guid ReservationId { get; init; }

    public Guid UnitId { get; init; }

    public Guid BuyerId { get; init; }

    public Guid DevelopmentId { get; init; }

    public string Currency { get; set; } = "GBP";

    public BasketState State { get; set; }

    /// <summary>Why the basket is Open again (a failed revalidation, a refund, an expired Checkout page), for My Home.</summary>
    public string? Notice { get; set; }

    /// <summary>Counts Open → Confirming moves; with the basket ID it is the Checkout Session's idempotency key.</summary>
    public int CheckoutAttempt { get; set; }

    public string? SessionId { get; set; }

    public string? CheckoutUrl { get; set; }

    public DateTimeOffset? CheckoutExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? PaidAt { get; set; }

    public List<BasketItem> Items { get; } = [];

    public decimal Total => Items.Sum(i => i.UnitPrice * i.Quantity);
}

/// <summary>C10 Lab 2: one extra in a basket, at the price it had when the buyer added it.</summary>
internal sealed class BasketItem
{
    public Guid BasketId { get; init; }

    public Guid ExtraId { get; init; }

    public string Name { get; init; } = "";

    public int Quantity { get; set; }

    public decimal UnitPrice { get; init; }
}

internal enum OrderStatus
{
    Paid,
    RefundPending,
    Refunded,
}

/// <summary>
/// C10 Lab 2: what one Checkout Session's payment became. Keyed by the session, so a redelivered webhook finds it and
/// records nothing new. Paid orders' lines are what the home has bought; a payment that failed revalidation is refunded whole.
/// </summary>
internal sealed class ExtrasOrder
{
    public string SessionId { get; init; } = "";

    public Guid BasketId { get; init; }

    public Guid UnitId { get; init; }

    public OrderStatus Status { get; set; }

    public long AmountMinor { get; init; }

    public string Currency { get; init; } = "";

    public string PaymentIntentId { get; init; } = "";

    public string? Reason { get; set; }

    public string? RefundId { get; set; }

    public DateTimeOffset RecordedAt { get; init; }

    public DateTimeOffset? RefundedAt { get; set; }

    public List<OrderLine> Lines { get; } = [];
}

internal sealed class OrderLine
{
    public string SessionId { get; init; } = "";

    public Guid ExtraId { get; init; }

    public string Name { get; init; } = "";

    public int Quantity { get; init; }

    public decimal UnitPrice { get; init; }
}

/// <summary>
/// C10 Lab 2: the rules every basket item must meet, checked when it's added, when Checkout starts and when the payment
/// arrives: still open, within its quantity limit, and no conflict with the basket or with what the home already bought.
/// </summary>
internal static class BasketRules
{
    public sealed record Wanted(Guid ExtraId, int Quantity);

    /// <summary>Null when every wanted item is allowed; otherwise the first reason, in words a buyer can read.</summary>
    public static string? Check(IReadOnlyList<Wanted> wanted, IReadOnlyDictionary<Guid, ExtraDefinition> extras, Milestone? latest,
        IReadOnlyList<Wanted> bought)
    {
        foreach (var item in wanted)
        {
            if (!extras.TryGetValue(item.ExtraId, out var extra))
            {
                return "That extra isn't offered for this home.";
            }

            if (!ExtrasRules.IsOpen(extra, latest))
            {
                return $"{extra.Name} is no longer available: it closed at {extra.CloseMilestone}.";
            }

            var already = bought.Where(b => b.ExtraId == item.ExtraId).Sum(b => b.Quantity);
            if (item.Quantity < 1 || item.Quantity + already > extra.MaxQuantity)
            {
                return $"{extra.Name} is limited to {extra.MaxQuantity} per home.";
            }

            if (extra.ConflictGroup is { } group)
            {
                var clash = wanted.Concat(bought)
                    .Where(o => o.ExtraId != item.ExtraId && extras.TryGetValue(o.ExtraId, out var other) && other.ConflictGroup == group)
                    .Select(o => extras[o.ExtraId].Name).FirstOrDefault();
                if (clash is not null)
                {
                    return $"{extra.Name} can't be chosen with {clash}.";
                }
            }
        }

        return null;
    }
}
