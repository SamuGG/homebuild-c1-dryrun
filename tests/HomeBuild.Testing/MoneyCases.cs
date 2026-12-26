using System.Globalization;

namespace HomeBuild.Testing;

/// <summary>
/// How an amount reads, for both formatters: the API and the web app each have their own, because the web app doesn't
/// reference the domain. One table keeps them saying the same.
/// </summary>
public static class MoneyCases
{
    private static readonly string[] Cultures = ["es-ES", "en-GB"];

    private static readonly (string Name, decimal Amount, string Currency, string Text)[] Amounts =
    [
        ("whole pounds", 436_000.00m, "GBP", "£436,000"),
        ("the database's trailing zeros", 21_800.0000m, "GBP", "£21,800"),
        ("pence", 12_499.95m, "GBP", "£12,499.95"),
        ("fifty pence", 0.5m, "GBP", "£0.50"),
        ("nothing", 0m, "GBP", "£0"),
        ("less than a penny short of a pound", 249_999.999m, "GBP", "£250,000"),
        ("whole euros", 1_250m, "EUR", "1,250 EUR"),
        ("euros and cents", 1_250.5m, "EUR", "1,250.50 EUR"),
    ];

    /// <summary>Every amount on a machine set to Spain (decimal comma), then on one set to the UK.</summary>
    public static IEnumerable<TestDataRow<(string Culture, decimal Amount, string Currency, string Text)>> InEachCulture() =>
        from culture in Cultures
        from c in Amounts
        select new TestDataRow<(string, decimal, string, string)>((culture, c.Amount, c.Currency, c.Text), DisplayName: $"{c.Name}, {culture}");

    /// <summary>Runs the action as if on a machine with that culture, then puts the test's own back.</summary>
    public static T In<T>(string culture, Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}