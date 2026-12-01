namespace HomeBuild.Domain.Tests;

public sealed class ReservationTests
{
    [Test]
    public async Task Reservation_expires_after_hold_period()
    {
        var reservation = AReservation().ReservedAt(Now).Build();

        await Assert.That(reservation.ExpiresAt).IsEqualTo(Now.Add(HoldPeriod));
        await Assert.That(reservation.IsExpiredAt(Now.Add(HoldPeriod).AddTicks(-1))).IsFalse();
        await Assert.That(reservation.IsExpiredAt(Now.Add(HoldPeriod))).IsTrue();
    }
}
