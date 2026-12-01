using Microsoft.Extensions.Time.Testing;

namespace HomeBuild.Domain.Tests;

/// <summary>
/// C6 Lab 5: the expiry checks, made deterministic. Each test has its own clock (a FakeTimeProvider, C1's TimeProvider) and
/// its own data; nothing is shared between tests and nothing reads the wall clock.
/// (The flaky version read DateTimeOffset.UtcNow and shared a static list: 23 of 50 seeded orders failed, and with a
/// 5 µs margin the clock alone failed it 20 times out of 20.)
/// </summary>
public sealed class ExpiryCheckTests
{
    [Test]
    public async Task Reservation_held_until_just_after_now_is_not_expired()
    {
        var clock = new FakeTimeProvider(Now);
        var reservation = AReservation().ReservedAt(clock.GetUtcNow() - HoldPeriod + TimeSpan.FromMilliseconds(2)).Build();

        await Assert.That(reservation.IsExpiredAt(clock.GetUtcNow())).IsFalse();

        clock.Advance(TimeSpan.FromMilliseconds(2));
        await Assert.That(reservation.IsExpiredAt(clock.GetUtcNow())).IsTrue();
    }

    [Test]
    public async Task Reservations_within_their_hold_are_not_expired()
    {
        var clock = new FakeTimeProvider(Now);
        Reservation[] reservations = [AReservation().ReservedAt(clock.GetUtcNow()).Build(), AReservation().ReservedAt(clock.GetUtcNow().AddDays(-6)).Build()];

        await Assert.That(reservations).DoesNotContain(r => r.IsExpiredAt(clock.GetUtcNow()));
    }
}
