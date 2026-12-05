using HomeBuild.Domain;
using HomeBuild.Payments.Infrastructure;
using Stripe;

namespace HomeBuild.Payments.Tests;

/// <summary>
/// C8 Lab 1: opt-in, like C5's S3 tests. Creates one real test-mode Checkout Session and prints its URL to pay by hand.
/// Run with HOMEBUILD_STRIPE_TESTS=1 and STRIPE_SECRET_KEY set from user-secrets (never printed).
/// </summary>
public sealed class RealStripeTests
{
    [Test]
    public async Task Real_checkout_session_opens(CancellationToken cancellationToken)
    {
        Skip.Unless(Environment.GetEnvironmentVariable("HOMEBUILD_STRIPE_TESTS") == "1", "Set HOMEBUILD_STRIPE_TESTS=1 and STRIPE_SECRET_KEY to call Stripe's test mode.");
        var key = Environment.GetEnvironmentVariable("STRIPE_SECRET_KEY");
        await Assert.That(key).StartsWith("sk_test_");
        var gateway = PaymentsInfrastructure.CreateStripeGateway(new StripeClient(key), new OpenTransactions());
        var reservation = ReservationId.New();

        var session = await gateway.CreateCheckoutSessionAsync(new CheckoutSessionRequest(
            reservation, Guid.Parse("0199a4f0-0000-7000-8000-000000000001"), new UnitId(Guid.Parse("0199a4f0-0000-7000-8001-000000000002")),
            MinorUnits.From(new Money(1_000m, "GBP"))!.Value, "GBP", "Reservation deposit (dry run)",
            new Uri($"https://localhost:7088/my-home/deposit/{reservation.Value}/paid"), new Uri($"https://localhost:7088/my-home/deposit/{reservation.Value}/cancelled"),
            DateTimeOffset.UtcNow.AddHours(2)), cancellationToken);

        await Assert.That(session.Id).StartsWith("cs_test_");
        Console.WriteLine($"CHECKOUT {session.Id} {session.Url}");
    }
}
