namespace HomeBuild.Domain.Tests;

public sealed class ReservationTests
{
    [Fact]
    public void Reservation_expires_after_hold_period()
    {
        var now = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
        var unit = new Unit(UnitId.New(), DevelopmentId.New(), plotNumber: 3, new Money(200_000m, "GBP"));

        var reservation = Assert.IsType<Reserved>(
            unit.Reserve(BuyerId.New(), new Money(1_000m, "GBP"), new Money(500m, "GBP"), TimeSpan.FromDays(7), now).Value).Reservation;

        Assert.Equal(now.AddDays(7), reservation.ExpiresAt);
        Assert.False(reservation.IsExpiredAt(now.AddDays(7).AddTicks(-1)));
        Assert.True(reservation.IsExpiredAt(now.AddDays(7)));
    }
}
