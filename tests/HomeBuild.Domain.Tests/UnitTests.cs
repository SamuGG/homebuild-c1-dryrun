namespace HomeBuild.Domain.Tests;

public sealed class UnitTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
    private static readonly Money MinimumDeposit = new(500m, "GBP");
    private static readonly TimeSpan HoldPeriod = TimeSpan.FromDays(7);

    private static Unit NewUnit(decimal price = 250_000m) =>
        new(UnitId.New(), DevelopmentId.New(), plotNumber: 12, new Money(price, "GBP"));

    [Fact]
    public void Unit_rejects_zero_price() =>
        Assert.ThrowsAny<ArgumentException>(() => NewUnit(price: 0m));

    [Fact]
    public void Unit_rejects_default_id() =>
        Assert.ThrowsAny<ArgumentException>(() =>
            new Unit(default, DevelopmentId.New(), plotNumber: 12, new Money(250_000m, "GBP")));

    [Fact]
    public void Reserving_available_unit_creates_reservation_and_marks_unit_reserved()
    {
        var unit = NewUnit();
        var buyer = BuyerId.New();

        var reservation = Assert.IsType<Reserved>(
            unit.Reserve(buyer, new Money(1_000m, "GBP"), MinimumDeposit, HoldPeriod, Now).Value).Reservation;

        Assert.Equal(UnitStatus.Reserved, unit.Status);
        Assert.Equal(unit.Id, reservation.UnitId);
        Assert.Equal(buyer, reservation.BuyerId);
    }

    [Fact]
    public void Reserving_reserved_unit_fails()
    {
        var unit = NewUnit();
        unit.Reserve(BuyerId.New(), new Money(1_000m, "GBP"), MinimumDeposit, HoldPeriod, Now);

        var result = unit.Reserve(BuyerId.New(), new Money(1_000m, "GBP"), MinimumDeposit, HoldPeriod, Now);

        Assert.Equal(new UnitUnavailable(unit.Id, UnitStatus.Reserved), Assert.IsType<UnitUnavailable>(result.Value));
    }

    [Theory]
    [InlineData(499)]
    [InlineData(250_001)]
    public void Deposit_below_minimum_or_above_price_is_rejected(int deposit) =>
        Assert.IsType<DepositRejected>(
            NewUnit().Reserve(BuyerId.New(), new Money(deposit, "GBP"), MinimumDeposit, HoldPeriod, Now).Value);

    [Fact]
    public void Deposit_in_other_currency_is_rejected() =>
        Assert.ThrowsAny<ArgumentException>(() =>
            NewUnit().Reserve(BuyerId.New(), new Money(1_000m, "EUR"), MinimumDeposit, HoldPeriod, Now));
}
