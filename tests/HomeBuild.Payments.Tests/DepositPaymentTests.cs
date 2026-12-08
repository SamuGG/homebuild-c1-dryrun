using HomeBuild.Domain;
using HomeBuild.Payments;
using HomeBuild.Payments.Infrastructure;

using Microsoft.Extensions.Time.Testing;

namespace HomeBuild.Payments.Tests;

/// <summary>C6 Lab 4: the Payments core's rule, through its public contracts: a deposit is paid once.</summary>
public sealed class DepositPaymentTests
{
    private sealed class FakeGateway : IPaymentGateway
    {
        public int Charges;

        public Task<GatewayCharge> ChargeAsync(Money amount, string idempotencyKey, CancellationToken cancellationToken)
        {
            Charges++;
            return Task.FromResult(new GatewayCharge(true, $"pay_{Charges}", null));
        }

        public Task<CheckoutSession> CreateCheckoutSessionAsync(CheckoutSessionRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string> RefundAsync(RefundRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CheckoutSession> CreateLineItemCheckoutSessionAsync(LineItemCheckoutRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    [Test]
    public async Task Deposit_is_paid_once(CancellationToken cancellationToken)
    {
        var gateway = new FakeGateway();
        var payments = DepositPayments.Create(gateway, PaymentsInfrastructure.CreateLedger(), new FakeTimeProvider());
        var command = new PayDeposit(ReservationId.New(), new Money(1_000m, "GBP"), "key-1");

        var first = await payments.PayAsync(command, cancellationToken);
        var second = await payments.PayAsync(command with { IdempotencyKey = "key-2" }, cancellationToken);

        await Assert.That(first).IsTypeOf<Paid>();
        await Assert.That(second).IsTypeOf<AlreadyPaid>();
        await Assert.That(gateway.Charges).IsEqualTo(1);
    }

    [Test]
    public async Task Payment_references_start_with_pay()
    {
        // An internal helper: visible here only through InternalsVisibleTo for this test project.
        await Assert.That(PaymentReferences.LooksValid("pay_1")).IsTrue();
    }
}