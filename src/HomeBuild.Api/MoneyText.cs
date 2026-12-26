using System.Globalization;

using HomeBuild.Domain;

namespace HomeBuild.Api;

/// <summary>
/// An amount as a person reads it, written for the UK whatever the machine's settings: £436,000, £12,499.95, 1,250 EUR.
/// For messages only: JSON fields, CSV and logs stay plain numbers. The web app has its own copy, because it doesn't
/// reference the domain; <c>MoneyCases</c> tests both.
/// </summary>
internal static class MoneyText
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    public static string Of(Money money)
    {
        // Decide on the rounded amount: £249,999.999 is £250,000, not £250,000.00.
        var rounded = Math.Round(money.Amount, 2, MidpointRounding.AwayFromZero);
        var number = rounded.ToString(rounded == decimal.Truncate(rounded) ? "N0" : "N2", Uk);
        return money.Currency == "GBP" ? $"£{number}" : $"{number} {money.Currency}";
    }
}