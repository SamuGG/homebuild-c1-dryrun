using System.Globalization;

namespace HomeBuild.Web.Components.Ui;

/// <summary>
/// An amount as a person reads it, written for the UK whatever the machine's settings: £436,000, £12,499.95, 1,250 EUR.
/// The API has its own copy for its messages, because the web app doesn't reference the domain; <c>MoneyCases</c> tests both.
/// </summary>
public static class MoneyText
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    public static string Of(decimal amount, string currency)
    {
        // Decide on the rounded amount: £249,999.999 is £250,000, not £250,000.00.
        var rounded = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        var number = rounded.ToString(rounded == decimal.Truncate(rounded) ? "N0" : "N2", Uk);
        return currency == "GBP" ? $"£{number}" : $"{number} {currency}";
    }
}