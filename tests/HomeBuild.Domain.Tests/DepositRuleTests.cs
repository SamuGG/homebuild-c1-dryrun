namespace HomeBuild.Domain.Tests;

/// <summary>C6 Lab 2: the deposit rule's boundaries as named rows (docs/testing.md lists them).</summary>
public sealed class DepositRuleTests
{
    private const decimal Price = 250_000m;
    private const decimal Minimum = 500m;

    public static IEnumerable<TestDataRow<(decimal Deposit, bool Accepted)>> Boundaries()
    {
        yield return new((0m, false), DisplayName: "zero");
        yield return new((Minimum - 0.01m, false), DisplayName: "minimum minus one penny");
        yield return new((Minimum, true), DisplayName: "minimum");
        yield return new((Minimum + 0.01m, true), DisplayName: "minimum plus one penny");
        yield return new((Price - 0.01m, true), DisplayName: "price minus one penny");
        yield return new((Price, true), DisplayName: "the price");
        yield return new((Price + 0.01m, false), DisplayName: "price plus one penny");
    }

    [Test]
    [MethodDataSource(nameof(Boundaries))]
    public async Task Deposit_is_accepted_only_between_minimum_and_price(decimal deposit, bool accepted)
    {
        var result = AUnit().PricedAt(Price).Build().Reserve(BuyerId.New(), Pounds(deposit), Pounds(Minimum), HoldPeriod, Now);

        await Assert.That(result.Value is Reserved).IsEqualTo(accepted);
    }

    [Test]
    public async Task Deposit_in_another_currency_than_the_price_throws()
    {
        Assert.ThrowsExactly<ArgumentException>(() => AUnit().PricedAt(Price).Build().Reserve(BuyerId.New(), new Money(Minimum, "EUR"), Pounds(Minimum), HoldPeriod, Now));
    }
}
