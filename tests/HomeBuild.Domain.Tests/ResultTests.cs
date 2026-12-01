namespace HomeBuild.Domain.Tests;

/// <summary>Lab 3 acceptance tests: business outcomes are results; programming errors still throw.</summary>
public sealed class ResultTests
{
    [Test]
    public async Task Reserving_available_unit_returns_Reserved()
    {
        await Assert.That(AUnit().Build().Reserve(BuyerId.New(), Pounds(1_000m), MinimumDeposit, HoldPeriod, Now).Value).IsTypeOf<Reserved>();
    }

    [Test]
    public async Task Reserving_reserved_unit_returns_UnitUnavailable()
    {
        var unit = AUnit().Reserved().Build();

        var result = unit.Reserve(BuyerId.New(), Pounds(1_000m), MinimumDeposit, HoldPeriod, Now);

        await Assert.That((await Assert.That(result.Value).IsTypeOf<UnitUnavailable>())!.Status).IsEqualTo(UnitStatus.Reserved);
    }

    [Test]
    public async Task Deposit_below_minimum_returns_DepositRejected()
    {
        var rejected = (await Assert.That(AUnit().PricedAt(250_000m).Build().Reserve(BuyerId.New(), Pounds(100m), MinimumDeposit, HoldPeriod, Now).Value).IsTypeOf<DepositRejected>())!;

        await Assert.That(rejected.Minimum).IsEqualTo(MinimumDeposit);
        await Assert.That(rejected.Maximum).IsEqualTo(Pounds(250_000m));
        await Assert.That(rejected.Offered).IsEqualTo(Pounds(100m));
    }

    [Test]
    public async Task Held_reservation_past_expiry_becomes_Expired()
    {
        var reservation = AReservation().Build();

        var result = reservation.Expire(Now + HoldPeriod);

        await Assert.That((await Assert.That(result.Value).IsTypeOf<Transitioned>())!.To).IsTypeOf<Expired>();
        await Assert.That(reservation.State).IsTypeOf<Expired>();
    }

    [Test]
    public async Task Expired_reservation_cannot_be_confirmed()
    {
        var reservation = AReservation().Expired().Build();

        var result = reservation.Confirm(Now + HoldPeriod + TimeSpan.FromMinutes(1));

        await Assert.That((await Assert.That(result.Value).IsTypeOf<InvalidTransition>())!.From).IsTypeOf<Expired>();
    }

    [Test]
    public async Task Adding_money_in_different_currencies_still_throws()
    {
        await Assert.That(() => new Money(1m, "GBP") + new Money(1m, "EUR")).ThrowsExactly<InvalidOperationException>();
    }
}
