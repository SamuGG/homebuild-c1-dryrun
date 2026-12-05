using HomeBuild.Domain;

namespace HomeBuild.Payments;

// C6 Lab 4: the Payments module's public surface. Everything else in the module is internal.

/// <summary>Pay the deposit of a held reservation.</summary>
public sealed record PayDeposit(ReservationId ReservationId, Money Amount, string IdempotencyKey);

/// <summary>Raised once a reservation's deposit has been paid.</summary>
public sealed record DepositPaid(ReservationId ReservationId, Money Amount, string PaymentReference, DateTimeOffset PaidAt);

/// <summary>The outcome of <see cref="PayDeposit"/>.</summary>
public abstract record PayDepositResult;

public sealed record Paid(DepositPaid Event) : PayDepositResult;

public sealed record AlreadyPaid(ReservationId ReservationId) : PayDepositResult;

public sealed record PaymentDeclined(string Reason) : PayDepositResult;

/// <summary>The port to a payment provider (Stripe in C8). Implemented by HomeBuild.Payments.Infrastructure.</summary>
public interface IPaymentGateway
{
    Task<GatewayCharge> ChargeAsync(Money amount, string idempotencyKey, CancellationToken cancellationToken);

    /// <summary>C8 Lab 1: a hosted payment page for a deposit. The outcome arrives later by webhook (Lab 2).</summary>
    Task<CheckoutSession> CreateCheckoutSessionAsync(CheckoutSessionRequest request, CancellationToken cancellationToken);

    /// <summary>C8 Lab 5: refunds a payment (a late deposit). Returns the provider's refund ID.</summary>
    Task<string> RefundAsync(RefundRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// C8 Lab 5: a refund of one Checkout Session's payment. The key is per session, so a retried call (a redelivered event, a
/// second instance) returns the first refund instead of making another.
/// </summary>
public sealed record RefundRequest(string SessionId, string PaymentIntentId, long AmountMinor)
{
    public string IdempotencyKey => $"refund:{SessionId}";
}

/// <summary>What a Checkout Session is created from. <paramref name="AmountMinor"/> comes from <see cref="MinorUnits"/>.</summary>
public sealed record CheckoutSessionRequest(
    ReservationId ReservationId,
    Guid TenantId,
    UnitId UnitId,
    long AmountMinor,
    string Currency,
    string Description,
    Uri SuccessUrl,
    Uri CancelUrl,
    DateTimeOffset ExpiresAt)
{
    /// <summary>
    /// C8 Lab 3: passed to Stripe so a retried call returns the first session. Stripe refuses a key reused with different
    /// parameters, so the key covers everything that can change: the reservation and <see cref="ExpiresAt"/>.
    /// </summary>
    public string IdempotencyKey => $"deposit-session:{ReservationId.Value}:{ExpiresAt.ToUnixTimeSeconds()}";
}

public sealed record CheckoutSession(string Id, Uri Url);

public sealed record GatewayCharge(bool Succeeded, string Reference, string? DeclineReason);

/// <summary>The port to where paid deposits are recorded (EF Core in the infrastructure project).</summary>
public interface IDepositLedger
{
    Task<DepositPaid?> FindAsync(ReservationId reservationId, CancellationToken cancellationToken);

    Task RecordAsync(DepositPaid paid, CancellationToken cancellationToken);
}

/// <summary>What other modules call: one method, the command in, the result out.</summary>
public interface IDepositPayments
{
    Task<PayDepositResult> PayAsync(PayDeposit command, CancellationToken cancellationToken);
}

/// <summary>Builds the module's service from its ports (the API wires real adapters; tests pass fakes).</summary>
public static class DepositPayments
{
    public static IDepositPayments Create(IPaymentGateway gateway, IDepositLedger ledger, TimeProvider clock) =>
        new DepositPaymentHandler(gateway, ledger, clock);
}
