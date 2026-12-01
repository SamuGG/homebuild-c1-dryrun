namespace HomeBuild.Domain.Tests;

/// <summary>C6 Lab 2: Money's boundaries as named rows.</summary>
public sealed class MoneyRuleTests
{
    public static TheoryData<decimal, string, bool> Construction =>
    [
        new TheoryDataRow<decimal, string, bool>(-0.01m, "GBP", false).WithTestDisplayName("minus one penny"),
        new TheoryDataRow<decimal, string, bool>(0m, "GBP", true).WithTestDisplayName("zero"),
        new TheoryDataRow<decimal, string, bool>(0.01m, "GBP", true).WithTestDisplayName("one penny"),
        new TheoryDataRow<decimal, string, bool>(1m, "gbp", false).WithTestDisplayName("lower-case currency"),
        new TheoryDataRow<decimal, string, bool>(1m, "GB", false).WithTestDisplayName("two-letter currency"),
        new TheoryDataRow<decimal, string, bool>(1m, "GBPX", false).WithTestDisplayName("four-letter currency"),
        new TheoryDataRow<decimal, string, bool>(1m, "G1P", false).WithTestDisplayName("digit in currency"),
    ];

    [Theory]
    [MemberData(nameof(Construction))]
    public void Money_accepts_only_non_negative_amounts_in_ISO_currencies(decimal amount, string currency, bool valid)
    {
        var created = Record.Exception(() => new Money(amount, currency)) is null;

        Assert.Equal(valid, created);
    }

    [Fact]
    public void Adding_same_currency_sums_the_amounts() =>
        Assert.Equal(Pounds(1_500.01m), Pounds(1_000m) + Pounds(500.01m));

    [Fact]
    public void Adding_mixed_currencies_throws() =>
        Assert.Throws<InvalidOperationException>(() => Pounds(1m) + new Money(1m, "EUR"));
}
