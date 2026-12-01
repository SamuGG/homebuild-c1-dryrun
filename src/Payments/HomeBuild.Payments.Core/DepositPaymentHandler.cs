using HomeBuild.Domain;

namespace HomeBuild.Payments;

/// <summary>The rule: a deposit is paid once. A second payment for the same reservation is <see cref="AlreadyPaid"/>, not a charge.</summary>
internal sealed class DepositPaymentHandler(IPaymentGateway gateway, IDepositLedger ledger, TimeProvider clock) : IDepositPayments
{
    public async Task<PayDepositResult> PayAsync(PayDeposit command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await ledger.FindAsync(command.ReservationId, cancellationToken) is not null)
        {
            return new AlreadyPaid(command.ReservationId);
        }

        var charge = await gateway.ChargeAsync(command.Amount, command.IdempotencyKey, cancellationToken);
        if (!charge.Succeeded)
        {
            return new PaymentDeclined(charge.DeclineReason ?? "declined");
        }

        var paid = new DepositPaid(command.ReservationId, command.Amount, charge.Reference, clock.GetUtcNow());
        await ledger.RecordAsync(paid, cancellationToken);
        return new Paid(paid);
    }
}

/// <summary>An internal helper the API must not reach (C6 Lab 4's compile check).</summary>
internal static class PaymentReferences
{
    public static bool LooksValid(string reference) => reference.StartsWith("pay_", StringComparison.Ordinal);
}
