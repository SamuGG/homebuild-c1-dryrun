namespace HomeBuild.Domain.Tests;

public sealed class MoneyTests
{
    [Fact]
    public void Money_rejects_negative_amount() =>
        Assert.ThrowsAny<ArgumentException>(() => new Money(-1m, "GBP"));

    [Fact]
    public void Money_values_with_same_amount_and_currency_are_equal() =>
        Assert.Equal(new Money(250m, "GBP"), new Money(250m, "GBP"));

    [Fact]
    public void Adding_money_in_different_currencies_throws() =>
        Assert.Throws<InvalidOperationException>(() => new Money(1m, "GBP") + new Money(1m, "EUR"));
}
