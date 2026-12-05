using HomeBuild.Domain;

namespace HomeBuild.Payments;

/// <summary>C8 Lab 1: the one place <see cref="Money"/> becomes the integer minor units a provider charges (pence, cents, yen).</summary>
public static class MinorUnits
{
    // ISO 4217 currencies with no minor unit, as Stripe lists them (https://docs.stripe.com/currencies#zero-decimal).
    private static readonly HashSet<string> ZeroDecimal =
        ["BIF", "CLP", "DJF", "GNF", "JPY", "KMF", "KRW", "MGA", "PYG", "RWF", "UGX", "VND", "VUV", "XAF", "XOF", "XPF"];

    /// <summary>The amount in minor units, or null when it can't be charged exactly (never rounded).</summary>
    public static long? From(Money money)
    {
        ArgumentNullException.ThrowIfNull(money);
        var factor = ZeroDecimal.Contains(money.Currency) ? 1m : 100m;
        var minor = money.Amount * factor;
        return minor == decimal.Truncate(minor) && minor <= long.MaxValue ? (long)minor : null;
    }
}
