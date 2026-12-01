namespace HomeBuild.Domain.Tests;

/// <summary>Lab 3 acceptance tests: business outcomes are results; programming errors still throw.</summary>
public sealed class ResultTests
{
    [Fact]
    public void Reserving_available_unit_returns_Reserved() =>
        Assert.IsType<Reserved>(AUnit().Build().Reserve(BuyerId.New(), Pounds(1_000m), MinimumDeposit, HoldPeriod, Now).Value);

    [Fact]
    public void Reserving_reserved_unit_returns_UnitUnavailable()
    {
        var unit = AUnit().Reserved().Build();

        var result = unit.Reserve(BuyerId.New(), Pounds(1_000m), MinimumDeposit, HoldPeriod, Now);

        Assert.Equal(UnitStatus.Reserved, Assert.IsType<UnitUnavailable>(result.Value).Status);
    }

    [Fact]
    public void Deposit_below_minimum_returns_DepositRejected()
    {
        var rejected = Assert.IsType<DepositRejected>(AUnit().PricedAt(250_000m).Build().Reserve(BuyerId.New(), Pounds(100m), MinimumDeposit, HoldPeriod, Now).Value);

        Assert.Equal(MinimumDeposit, rejected.Minimum);
        Assert.Equal(Pounds(250_000m), rejected.Maximum);
        Assert.Equal(Pounds(100m), rejected.Offered);
    }

    [Fact]
    public void Held_reservation_past_expiry_becomes_Expired()
    {
        var reservation = AReservation().Build();

        var result = reservation.Expire(Now + HoldPeriod);

        Assert.IsType<Expired>(Assert.IsType<Transitioned>(result.Value).To);
        Assert.IsType<Expired>(reservation.State);
    }

    [Fact]
    public void Expired_reservation_cannot_be_confirmed()
    {
        var reservation = AReservation().Expired().Build();

        var result = reservation.Confirm(Now + HoldPeriod + TimeSpan.FromMinutes(1));

        Assert.IsType<Expired>(Assert.IsType<InvalidTransition>(result.Value).From);
    }

    [Fact]
    public void Adding_money_in_different_currencies_still_throws() =>
        Assert.Throws<InvalidOperationException>(() => new Money(1m, "GBP") + new Money(1m, "EUR"));
}
