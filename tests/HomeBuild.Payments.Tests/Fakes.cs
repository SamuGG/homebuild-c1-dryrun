using System.Collections.Concurrent;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

namespace HomeBuild.Payments.Tests;

/// <summary>C7 Lab 6: the fake gateway the core's tests use until C8's Stripe adapter. Counts charges; can decline.</summary>
public sealed class FakePaymentGateway(string? declineReason = null) : IPaymentGateway
{
    public int Charges { get; private set; }

    public Task<GatewayCharge> ChargeAsync(Money amount, string idempotencyKey, CancellationToken cancellationToken)
    {
        Charges++;
        return Task.FromResult(declineReason is null ? new GatewayCharge(true, $"pay_{Charges}", null) : new GatewayCharge(false, "", declineReason));
    }

    public List<CheckoutSessionRequest> Sessions { get; } = [];

    public Task<CheckoutSession> CreateCheckoutSessionAsync(CheckoutSessionRequest request, CancellationToken cancellationToken)
    {
        Sessions.Add(request);
        return Task.FromResult(new CheckoutSession($"cs_test_{Sessions.Count}", new Uri($"https://checkout.stripe.test/{Sessions.Count}")));
    }

    public List<LineItemCheckoutRequest> LineItemSessions { get; } = [];

    public Task<CheckoutSession> CreateLineItemCheckoutSessionAsync(LineItemCheckoutRequest request, CancellationToken cancellationToken)
    {
        LineItemSessions.Add(request);
        return Task.FromResult(new CheckoutSession($"cs_test_items_{LineItemSessions.Count}", new Uri($"https://checkout.stripe.test/items/{LineItemSessions.Count}")));
    }

    public List<RefundRequest> Refunds { get; } = [];

    public Task<string> RefundAsync(RefundRequest request, CancellationToken cancellationToken)
    {
        Refunds.Add(request);
        return Task.FromResult($"re_test_{Refunds.Count}");
    }
}

/// <summary>An in-memory <see cref="IPaymentStore"/>: the core's tests need no database.</summary>
public sealed class InMemoryPaymentStore : IPaymentStore
{
    private readonly ConcurrentDictionary<(UnitId, Milestone), StagePayment> payments = new();

    public Task<bool> TryRecordDueAsync(StagePaymentDue due, CancellationToken cancellationToken) =>
        Task.FromResult(payments.TryAdd((due.UnitId, due.Milestone), new StagePayment(due)));

    public Task<StagePayment?> FindAsync(UnitId unitId, Milestone milestone, CancellationToken cancellationToken) =>
        Task.FromResult(payments.TryGetValue((unitId, milestone), out var p) ? p : null);

    public Task MarkPaidAsync(UnitId unitId, Milestone milestone, string paymentReference, DateTimeOffset paidAt, CancellationToken cancellationToken)
    {
        payments.AddOrUpdate((unitId, milestone), _ => throw new InvalidOperationException("Not due."), (_, p) => p with { PaidAt = paidAt, PaymentReference = paymentReference });
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<StagePaymentDue>> UnpaidDueBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StagePaymentDue>>([.. payments.Values.Where(p => !p.IsPaid && p.Due.DueFrom < cutoff).Select(p => p.Due).OrderBy(d => d.DueFrom)]);
}
