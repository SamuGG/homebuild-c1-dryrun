namespace HomeBuild.Domain.Tests;

/// <summary>C6 Lab 2: Money's boundaries as named rows.</summary>
public sealed class MoneyRuleTests
{
    public static IEnumerable<TestDataRow<(decimal Amount, string Currency, bool Valid)>> Construction()
    {
        yield return new((-0.01m, "GBP", false), DisplayName: "minus one penny");
        yield return new((0m, "GBP", true), DisplayName: "zero");
        yield return new((0.01m, "GBP", true), DisplayName: "one penny");
        yield return new((1m, "gbp", false), DisplayName: "lower-case currency");
        yield return new((1m, "GB", false), DisplayName: "two-letter currency");
        yield return new((1m, "GBPX", false), DisplayName: "four-letter currency");
        yield return new((1m, "G1P", false), DisplayName: "digit in currency");
    }

    [Test]
    [MethodDataSource(nameof(Construction))]
    public async Task Money_accepts_only_non_negative_amounts_in_ISO_currencies(decimal amount, string currency, bool valid)
    {
        bool created;
        try
        {
            _ = new Money(amount, currency);
            created = true;
        }
        catch (ArgumentException)
        {
            created = false;
        }

        await Assert.That(created).IsEqualTo(valid);
    }

    [Test]
    public async Task Adding_same_currency_sums_the_amounts()
    {
        await Assert.That(Pounds(1_000m) + Pounds(500.01m)).IsEqualTo(Pounds(1_500.01m));
    }

    [Test]
    public async Task Adding_mixed_currencies_throws()
    {
        await Assert.That(() => Pounds(1m) + new Money(1m, "EUR")).ThrowsExactly<InvalidOperationException>();
    }
}
