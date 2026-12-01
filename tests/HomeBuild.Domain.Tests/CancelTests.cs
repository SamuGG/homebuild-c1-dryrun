namespace HomeBuild.Domain.Tests;

public sealed class CancelTests
{
    private static (Unit Unit, Reservation Reservation) Reserve()
    {
        var (reservation, unit) = AReservation().BuildWithUnit();
        return (unit!, reservation);
    }

    [Test]
    public async Task Held_reservation_can_be_cancelled()
    {
        var (_, reservation) = Reserve();

        await Assert.That(reservation.Cancel(Now).Value).IsTypeOf<Transitioned>();
        await Assert.That(reservation.State).IsTypeOf<Cancelled>();
    }

    [Test]
    public async Task Confirmed_reservation_can_be_cancelled()
    {
        // C4 Lab 4: staff may cancel after the deposit; the API keeps buyers to Held.
        var (_, reservation) = Reserve();
        await Assert.That(reservation.Confirm(Now).Value).IsTypeOf<Transitioned>();

        await Assert.That(reservation.Cancel(Now.AddDays(1)).Value).IsTypeOf<Transitioned>();
        await Assert.That(reservation.State).IsTypeOf<Cancelled>();
    }

    [Test]
    public async Task Expired_reservation_cannot_be_cancelled()
    {
        var (_, reservation) = Reserve();
        reservation.Expire(Now.AddDays(7));

        await Assert.That(reservation.Cancel(Now.AddDays(8)).Value).IsTypeOf<InvalidTransition>();
    }

    [Test]
    public async Task Released_unit_is_available_again()
    {
        var (unit, _) = Reserve();

        unit.Release();

        await Assert.That(unit.Status).IsEqualTo(UnitStatus.Available);
    }

    [Test]
    public async Task Releasing_an_available_unit_throws()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => AUnit().Build().Release());
    }
}
