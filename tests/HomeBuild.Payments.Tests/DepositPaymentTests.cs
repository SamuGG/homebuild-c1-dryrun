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
    }

    [Fact]
    public async Task Deposit_is_paid_once()
    {
        var gateway = new FakeGateway();
        var payments = DepositPayments.Create(gateway, PaymentsInfrastructure.CreateLedger(), new FakeTimeProvider());
        var command = new PayDeposit(ReservationId.New(), new Money(1_000m, "GBP"), "key-1");

        var first = await payments.PayAsync(command, TestContext.Current.CancellationToken);
        var second = await payments.PayAsync(command with { IdempotencyKey = "key-2" }, TestContext.Current.CancellationToken);

        Assert.IsType<Paid>(first);
        Assert.IsType<AlreadyPaid>(second);
        Assert.Equal(1, gateway.Charges);
    }

    [Fact]
    public void Payment_references_start_with_pay() =>
        // An internal helper: visible here only through InternalsVisibleTo for this test project.
        Assert.True(PaymentReferences.LooksValid("pay_1"));
}
