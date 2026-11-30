namespace HomeBuild.Domain.Tests;

public sealed class CancelTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private static (Unit Unit, Reservation Reservation) Reserve()
    {
        var unit = new Unit(UnitId.New(), DevelopmentId.New(), 4, new Money(200_000m, "GBP"));
        var reservation = Assert.IsType<Reserved>(unit.Reserve(BuyerId.New(), new Money(1_000m, "GBP"), new Money(500m, "GBP"), TimeSpan.FromDays(7), Now).Value).Reservation;
        return (unit, reservation);
    }

    [Fact]
    public void Held_reservation_can_be_cancelled()
    {
        var (_, reservation) = Reserve();

        Assert.IsType<Transitioned>(reservation.Cancel(Now).Value);
        Assert.IsType<Cancelled>(reservation.State);
    }

    [Fact]
    public void Confirmed_reservation_can_be_cancelled()
    {
        // C4 Lab 4: staff may cancel after the deposit; the API keeps buyers to Held.
        var (_, reservation) = Reserve();
        Assert.IsType<Transitioned>(reservation.Confirm(Now).Value);

        Assert.IsType<Transitioned>(reservation.Cancel(Now.AddDays(1)).Value);
        Assert.IsType<Cancelled>(reservation.State);
    }

    [Fact]
    public void Expired_reservation_cannot_be_cancelled()
    {
        var (_, reservation) = Reserve();
        reservation.Expire(Now.AddDays(7));

        Assert.IsType<InvalidTransition>(reservation.Cancel(Now.AddDays(8)).Value);
    }

    [Fact]
    public void Released_unit_is_available_again()
    {
        var (unit, _) = Reserve();

        unit.Release();

        Assert.Equal(UnitStatus.Available, unit.Status);
    }

    [Fact]
    public void Releasing_an_available_unit_throws() =>
        Assert.Throws<InvalidOperationException>(() => new Unit(UnitId.New(), DevelopmentId.New(), 4, new Money(1m, "GBP")).Release());
}
