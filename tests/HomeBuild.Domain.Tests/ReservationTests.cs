namespace HomeBuild.Domain.Tests;

public sealed class ReservationTests
{
    [Fact]
    public void Reservation_expires_after_hold_period()
    {
        var reservation = AReservation().ReservedAt(Now).Build();

        Assert.Equal(Now.Add(HoldPeriod), reservation.ExpiresAt);
        Assert.False(reservation.IsExpiredAt(Now.Add(HoldPeriod).AddTicks(-1)));
        Assert.True(reservation.IsExpiredAt(Now.Add(HoldPeriod)));
    }
}
