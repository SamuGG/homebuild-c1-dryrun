namespace HomeBuild.Domain.Tests;

public sealed class MoneyTests
{
    [Test]
    public async Task Money_rejects_negative_amount()
    {
        await Assert.That(() => new Money(-1m, "GBP")).Throws<ArgumentException>();
    }

    [Test]
    public async Task Money_values_with_same_amount_and_currency_are_equal()
    {
        await Assert.That(new Money(250m, "GBP")).IsEqualTo(new Money(250m, "GBP"));
    }

    [Test]
    public async Task Adding_money_in_different_currencies_throws()
    {
        await Assert.That(() => new Money(1m, "GBP") + new Money(1m, "EUR")).ThrowsExactly<InvalidOperationException>();
    }
}
