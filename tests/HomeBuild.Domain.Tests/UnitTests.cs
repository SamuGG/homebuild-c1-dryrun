namespace HomeBuild.Domain.Tests;

public sealed class UnitTests
{
    [Fact]
    public void Unit_rejects_zero_price() =>
        Assert.ThrowsAny<ArgumentException>(() => AUnit().PricedAt(0m).Build());

    [Fact]
    public void Unit_rejects_default_id() =>
        Assert.ThrowsAny<ArgumentException>(() => AUnit().WithId(default).Build());

    [Fact]
    public void Reserving_available_unit_creates_reservation_and_marks_unit_reserved()
    {
        var unit = AUnit().Build();
        var buyer = BuyerId.New();

        var reservation = Assert.IsType<Reserved>(unit.Reserve(buyer, Pounds(1_000m), MinimumDeposit, HoldPeriod, Now).Value).Reservation;

        Assert.Equal(UnitStatus.Reserved, unit.Status);
        Assert.Equal(unit.Id, reservation.UnitId);
        Assert.Equal(buyer, reservation.BuyerId);
    }

    [Fact]
    public void Reserving_reserved_unit_fails()
    {
        var unit = AUnit().Reserved().Build();

        var result = unit.Reserve(BuyerId.New(), Pounds(1_000m), MinimumDeposit, HoldPeriod, Now);

        Assert.IsType<UnitUnavailable>(result.Value);
    }

    [Theory]
    [InlineData(499)]
    [InlineData(250_001)]
    public void Deposit_below_minimum_or_above_price_is_rejected(int deposit) =>
        Assert.IsType<DepositRejected>(AUnit().PricedAt(250_000m).Build().Reserve(BuyerId.New(), Pounds(deposit), MinimumDeposit, HoldPeriod, Now).Value);

    [Fact]
    public void Deposit_in_other_currency_is_rejected()
    {
        // "Other" relative to the unit's price, not a fixed currency: the test holds whatever the builders' default is.
        var unit = AUnit().Build();
        var other = unit.Price.Currency == "EUR" ? "USD" : "EUR";

        Assert.ThrowsAny<ArgumentException>(() => unit.Reserve(BuyerId.New(), new Money(1_000m, other), MinimumDeposit, HoldPeriod, Now));
    }
}
