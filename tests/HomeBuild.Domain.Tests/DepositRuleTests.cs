namespace HomeBuild.Domain.Tests;

/// <summary>C6 Lab 2: the deposit rule's boundaries as named rows (docs/testing.md lists them).</summary>
public sealed class DepositRuleTests
{
    private const decimal Price = 250_000m;
    private const decimal Minimum = 500m;

    public static TheoryData<decimal, bool> Boundaries =>
    [
        new TheoryDataRow<decimal, bool>(0m, false).WithTestDisplayName("zero"),
        new TheoryDataRow<decimal, bool>(Minimum - 0.01m, false).WithTestDisplayName("minimum minus one penny"),
        new TheoryDataRow<decimal, bool>(Minimum, true).WithTestDisplayName("minimum"),
        new TheoryDataRow<decimal, bool>(Minimum + 0.01m, true).WithTestDisplayName("minimum plus one penny"),
        new TheoryDataRow<decimal, bool>(Price - 0.01m, true).WithTestDisplayName("price minus one penny"),
        new TheoryDataRow<decimal, bool>(Price, true).WithTestDisplayName("the price"),
        new TheoryDataRow<decimal, bool>(Price + 0.01m, false).WithTestDisplayName("price plus one penny"),
    ];

    [Theory]
    [MemberData(nameof(Boundaries))]
    public void Deposit_is_accepted_only_between_minimum_and_price(decimal deposit, bool accepted)
    {
        var result = AUnit().PricedAt(Price).Build().Reserve(BuyerId.New(), Pounds(deposit), Pounds(Minimum), HoldPeriod, Now);

        Assert.Equal(accepted, result.Value is Reserved);
    }

    [Fact]
    public void Deposit_in_another_currency_than_the_price_throws() =>
        Assert.Throws<ArgumentException>(() => AUnit().PricedAt(Price).Build().Reserve(BuyerId.New(), new Money(Minimum, "EUR"), Pounds(Minimum), HoldPeriod, Now));
}
