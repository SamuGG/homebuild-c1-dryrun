using System.Collections.Concurrent;

using HomeBuild.Domain;

namespace HomeBuild.Payments.Infrastructure;

/// <summary>C6 Lab 4: a placeholder ledger until C8's EF Core adapter. Internal: the API gets it through <see cref="PaymentsInfrastructure"/>.</summary>
internal sealed class InMemoryDepositLedger : IDepositLedger
{
    private readonly ConcurrentDictionary<ReservationId, DepositPaid> paid = new();

    public Task<DepositPaid?> FindAsync(ReservationId reservationId, CancellationToken cancellationToken) =>
        Task.FromResult(paid.TryGetValue(reservationId, out var p) ? p : null);

    public Task RecordAsync(DepositPaid deposit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(deposit);
        paid.TryAdd(deposit.ReservationId, deposit);
        return Task.CompletedTask;
    }
}

/// <summary>The adapters' public entry point.</summary>
public static class PaymentsInfrastructure
{
    public static IDepositLedger CreateLedger() => new InMemoryDepositLedger();

    /// <summary>C8 Lab 2: the EF Core ledger over the host's <see cref="PaymentsDbContext"/>.</summary>
    public static IDepositLedger CreateLedger(PaymentsDbContext db) => new EfDepositLedger(db);

    /// <summary>C7 Lab 6: the EF Core store over the host's <see cref="PaymentsDbContext"/>.</summary>
    public static IPaymentStore CreateStore(PaymentsDbContext db) => new EfPaymentStore(db);

    /// <summary>C8 Lab 1: the Stripe adapter. Tests pass a <c>StripeClient</c> over a stub HTTP handler.</summary>
    public static IPaymentGateway CreateStripeGateway(Stripe.IStripeClient stripe, OpenTransactions transactions) => new StripePaymentGateway(stripe, transactions);
}