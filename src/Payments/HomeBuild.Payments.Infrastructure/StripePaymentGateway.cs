using System.Globalization;

using HomeBuild.Domain;

using Stripe;
using Stripe.Checkout;

namespace HomeBuild.Payments.Infrastructure;

/// <summary>C8 Lab 1: the Stripe adapter for <see cref="IPaymentGateway"/>. Stripe types stay in this project.</summary>
internal sealed class StripePaymentGateway(IStripeClient stripe, OpenTransactions transactions) : IPaymentGateway
{
    public Task<GatewayCharge> ChargeAsync(Money amount, string idempotencyKey, CancellationToken cancellationToken) =>
        // Charging a saved card off-session (stage payments) needs a Stripe customer and a saved payment method, which no
        // lab creates yet; deposits go through Checkout instead.
        throw new NotSupportedException("Direct charges are not wired to Stripe; deposits use Checkout.");

    public async Task<CheckoutSession> CreateCheckoutSessionAsync(CheckoutSessionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        // C8 Lab 4: write intent, commit, call out, record the result. A call inside a transaction can't be rolled back,
        // and under the execution strategy every retry would call Stripe again.
        EnsureNoTransaction();
        var options = new SessionCreateOptions
        {
            Mode = "payment",
            ClientReferenceId = request.ReservationId.Value.ToString(),
            Metadata = new Dictionary<string, string>
            {
                ["tenant_id"] = request.TenantId.ToString(),
                ["unit_id"] = request.UnitId.Value.ToString(),
                ["reservation_id"] = request.ReservationId.Value.ToString(),
            },
            LineItems =
            [
                new SessionLineItemOptions
                {
                    Quantity = 1,
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        Currency = request.Currency.ToLower(CultureInfo.InvariantCulture),
                        UnitAmount = request.AmountMinor,
                        ProductData = new SessionLineItemPriceDataProductDataOptions { Name = request.Description },
                    },
                },
            ],
            SuccessUrl = request.SuccessUrl.ToString(),
            CancelUrl = request.CancelUrl.ToString(),
            ExpiresAt = request.ExpiresAt.UtcDateTime,
        };
        var session = await new SessionService(stripe).CreateAsync(options, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken);
        return new CheckoutSession(session.Id, new Uri(session.Url));
    }

    public async Task<CheckoutSession> CreateLineItemCheckoutSessionAsync(LineItemCheckoutRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureNoTransaction();
        var metadata = new Dictionary<string, string>(request.Metadata)
        {
            ["kind"] = request.Kind,
            ["tenant_id"] = request.TenantId.ToString(),
        };
        var currency = request.Currency.ToLower(CultureInfo.InvariantCulture);
        var options = new SessionCreateOptions
        {
            Mode = "payment",
            ClientReferenceId = request.ReferenceId,
            Metadata = metadata,
            LineItems = [.. request.Lines.Select(l => new SessionLineItemOptions
            {
                Quantity = l.Quantity,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = currency,
                    UnitAmount = l.UnitAmountMinor,
                    ProductData = new SessionLineItemPriceDataProductDataOptions { Name = l.Name },
                },
            })],
            SuccessUrl = request.SuccessUrl.ToString(),
            CancelUrl = request.CancelUrl.ToString(),
            ExpiresAt = request.ExpiresAt.UtcDateTime,
        };
        var session = await new SessionService(stripe).CreateAsync(options, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken);
        return new CheckoutSession(session.Id, new Uri(session.Url));
    }

    public async Task<string> RefundAsync(RefundRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureNoTransaction();
        var options = new RefundCreateOptions { PaymentIntent = request.PaymentIntentId, Amount = request.AmountMinor };
        var refund = await new RefundService(stripe).CreateAsync(options, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken);
        return refund.Id;
    }

    private void EnsureNoTransaction()
    {
        if (transactions.Any)
        {
            throw new InvalidOperationException("Stripe must not be called inside a database transaction: commit first, then call out.");
        }
    }
}