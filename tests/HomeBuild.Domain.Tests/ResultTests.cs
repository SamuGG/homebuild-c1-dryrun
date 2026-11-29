namespace HomeBuild.Domain.Tests;

/// <summary>Lab 3 acceptance tests: business outcomes are results; programming errors still throw.</summary>
public sealed class ResultTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
    private static readonly Money MinimumDeposit = new(500m, "GBP");
    private static readonly TimeSpan HoldPeriod = TimeSpan.FromDays(7);

    private static Unit NewUnit() => new(UnitId.New(), DevelopmentId.New(), plotNumber: 7, new Money(250_000m, "GBP"));

    private static Reservation NewReservation() =>
        Assert.IsType<Reserved>(NewUnit().Reserve(BuyerId.New(), new Money(1_000m, "GBP"), MinimumDeposit, HoldPeriod, Now).Value).Reservation;

    [Fact]
    public void Reserving_available_unit_returns_Reserved() =>
        Assert.IsType<Reserved>(NewUnit().Reserve(BuyerId.New(), new Money(1_000m, "GBP"), MinimumDeposit, HoldPeriod, Now).Value);

    [Fact]
    public void Reserving_reserved_unit_returns_UnitUnavailable()
    {
        var unit = NewUnit();
        unit.Reserve(BuyerId.New(), new Money(1_000m, "GBP"), MinimumDeposit, HoldPeriod, Now);

        var result = unit.Reserve(BuyerId.New(), new Money(1_000m, "GBP"), MinimumDeposit, HoldPeriod, Now);

        Assert.Equal(UnitStatus.Reserved, Assert.IsType<UnitUnavailable>(result.Value).Status);
    }

    [Fact]
    public void Deposit_below_minimum_returns_DepositRejected()
    {
        var result = NewUnit().Reserve(BuyerId.New(), new Money(100m, "GBP"), MinimumDeposit, HoldPeriod, Now);

        var rejected = Assert.IsType<DepositRejected>(result.Value);
        Assert.Equal(MinimumDeposit, rejected.Minimum);
        Assert.Equal(new Money(100m, "GBP"), rejected.Offered);
    }

    [Fact]
    public void Held_reservation_past_expiry_becomes_Expired()
    {
        var reservation = NewReservation();

        var result = reservation.Expire(Now + HoldPeriod);

        Assert.IsType<Expired>(Assert.IsType<Transitioned>(result.Value).To);
        Assert.IsType<Expired>(reservation.State);
    }

    [Fact]
    public void Expired_reservation_cannot_be_confirmed()
    {
        var reservation = NewReservation();
        reservation.Expire(Now + HoldPeriod);

        var result = reservation.Confirm(Now + HoldPeriod + TimeSpan.FromMinutes(1));

        Assert.IsType<Expired>(Assert.IsType<InvalidTransition>(result.Value).From);
        Assert.IsType<Expired>(reservation.State);
    }

    [Fact]
    public void Adding_money_in_different_currencies_still_throws() =>
        Assert.Throws<InvalidOperationException>(() => new Money(1m, "GBP") + new Money(1m, "EUR"));
}
