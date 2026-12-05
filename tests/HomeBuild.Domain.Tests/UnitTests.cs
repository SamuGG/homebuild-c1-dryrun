namespace HomeBuild.Domain.Tests;

public sealed class UnitTests
{
    [Test]
    public async Task Unit_rejects_zero_price()
    {
        await Assert.That(() => AUnit().PricedAt(0m).Build()).Throws<ArgumentException>();
    }

    [Test]
    public async Task Unit_rejects_default_id()
    {
        await Assert.That(() => AUnit().WithId(default).Build()).Throws<ArgumentException>();
    }

    [Test]
    public async Task Reserving_available_unit_creates_reservation_and_marks_unit_reserved()
    {
        var unit = AUnit().Build();
        var buyer = BuyerId.New();

        var reservation = (await Assert.That(unit.Reserve(buyer, Pounds(1_000m), MinimumDeposit, HoldPeriod, Now).Value).IsTypeOf<Reserved>())!.Reservation;

        await Assert.That(unit.Status).IsEqualTo(UnitStatus.Reserved);
        await Assert.That(reservation.UnitId).IsEqualTo(unit.Id);
        await Assert.That(reservation.BuyerId).IsEqualTo(buyer);
    }

    [Test]
    public async Task Reserving_reserved_unit_fails()
    {
        var unit = AUnit().Reserved().Build();

        var result = unit.Reserve(BuyerId.New(), Pounds(1_000m), MinimumDeposit, HoldPeriod, Now);

        await Assert.That(result.Value).IsTypeOf<UnitUnavailable>();
    }

    [Test]
    [Arguments(499)]
    [Arguments(250_001)]
    public async Task Deposit_below_minimum_or_above_price_is_rejected(int deposit)
    {
        await Assert.That(AUnit().PricedAt(250_000m).Build().Reserve(BuyerId.New(), Pounds(deposit), MinimumDeposit, HoldPeriod, Now).Value).IsTypeOf<DepositRejected>();
    }

    [Test]
    public async Task Deposit_in_other_currency_is_rejected()
    {
        // "Other" relative to the unit's price, not a fixed currency: the test holds whatever the builders' default is.
        var unit = AUnit().Build();
        var other = unit.Price.Currency == "EUR" ? "USD" : "EUR";

        await Assert.That(() => unit.Reserve(BuyerId.New(), new Money(1_000m, other), MinimumDeposit, HoldPeriod, Now)).Throws<ArgumentException>();
    }

    [Test]
    public async Task Rehold_takes_an_available_unit_and_refuses_a_reserved_one()
    {
        // C8 Lab 5: a late deposit can re-hold the unit only while nobody else has it.
        var unit = new Unit(UnitId.New(), DevelopmentId.New(), 1, new Money(250_000m, "GBP"));

        await Assert.That(unit.Rehold()).IsTrue();
        await Assert.That(unit.Status).IsEqualTo(UnitStatus.Reserved);
        await Assert.That(unit.Rehold()).IsFalse();
    }
}
