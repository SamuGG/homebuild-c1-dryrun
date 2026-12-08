using HomeBuild.Api.Messaging;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;
using HomeBuild.Api.Modules.Extras;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Payments;
using HomeBuild.Payments.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

using Stripe;
using Stripe.Checkout;

namespace HomeBuild.Api.Modules.Payments.StripeWebhook;

/// <summary>
/// C8 Lab 2: Stripe's webhook. Anonymous and outside the rate limiter (called by Stripe's servers); the signature over the
/// raw body is its guard. Unversioned, so the tenant middleware leaves it alone: the tenant comes from the session's metadata.
/// </summary>
internal static partial class StripeWebhookEndpoint
{
    public const string SignatureHeader = "Stripe-Signature";

    public static IEndpointRouteBuilder MapStripeWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost("/webhooks/stripe", Receive)
            .WithName("StripeWebhook")
            .WithTags(PaymentsModule.Name)
            .ExcludeFromDescription()
            .AllowAnonymous()
            .DisableRateLimiting();
        return app;
    }

    static async Task<IResult> Receive(HttpRequest request, IOptions<PaymentsOptions> options, ILogger<WebhookLog> logger,
        TenantContext tenant, PaymentsDbContext db, DepositRecords deposits, IReservationConfirmations confirmations, IReservationQueries reservations, ReservationScheduling schedules,
        IPaymentGateway gateway, ExtrasCheckout extras, TimeProvider clock, CancellationToken cancellationToken)
    {
        // Without the header, EventUtility.ConstructEvent throws NullReferenceException, not StripeException.
        if (!request.Headers.TryGetValue(SignatureHeader, out var signature) || string.IsNullOrEmpty(signature))
        {
            LogRejected(logger, "missing Stripe-Signature header");
            return Results.BadRequest();
        }

        using var reader = new StreamReader(request.Body);
        var json = await reader.ReadToEndAsync(cancellationToken);
        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(json, signature!, options.Value.WebhookSecret ?? "");
        }
        catch (StripeException e)
        {
            LogRejected(logger, e.Message);
            return Results.BadRequest();
        }

        LogVerified(logger, stripeEvent.Type, stripeEvent.Id);
        if (stripeEvent.Type is EventTypes.CheckoutSessionCompleted or EventTypes.CheckoutSessionExpired
            && stripeEvent.Data.Object is Session { Metadata: { } extrasMetadata } extrasSession
            && extrasMetadata.TryGetValue("kind", out var kind) && kind == ExtrasCheckout.Kind)
        {
            // C10 Lab 2: a basket of extras, not a deposit. Extras decides; the order's session key makes a redelivery a no-op.
            if (!extrasMetadata.TryGetValue("tenant_id", out var extrasTenant) || !Guid.TryParse(extrasTenant, out var extrasTenantId)
                || !extrasMetadata.TryGetValue("basket_id", out var basketText) || !Guid.TryParse(basketText, out var basketId))
            {
                LogIgnored(logger, stripeEvent.Type, stripeEvent.Id);
                return Results.Ok();
            }

            tenant.TenantId = extrasTenantId;
            if (stripeEvent.Type == EventTypes.CheckoutSessionExpired)
            {
                await extras.ExpiredAsync(basketId, extrasSession.Id, cancellationToken);
                return Results.Ok();
            }

            var (_, finished) = await extras.PaidAsync(basketId, extrasSession.Id, extrasSession.PaymentIntentId ?? "", extrasSession.AmountTotal ?? 0,
                extrasSession.Currency ?? "", cancellationToken);
            return finished ? Results.Ok() : Results.StatusCode(StatusCodes.Status500InternalServerError);
        }

        if (stripeEvent.Type is not (EventTypes.CheckoutSessionCompleted or EventTypes.CheckoutSessionExpired)
            || stripeEvent.Data.Object is not Session session
            || !Guid.TryParse(session.ClientReferenceId, out var reservationGuid)
            || !session.Metadata.TryGetValue("tenant_id", out var tenantText) || !Guid.TryParse(tenantText, out var tenantId))
        {
            // Not a HomeBuild deposit session (stripe trigger, another integration): acknowledged and ignored.
            LogIgnored(logger, stripeEvent.Type, stripeEvent.Id);
            return Results.Ok();
        }

        // Row-level security: the tenant comes from the metadata HomeBuild wrote when it created the session.
        tenant.TenantId = tenantId;
        var reservationId = new ReservationId(reservationGuid);
        var now = clock.GetUtcNow();

        // The minimum, in one transaction: the event ID, the deposit and Sales' decision commit together or not at all.
        // C8 Lab 4: under the execution strategy, so a transient failure (even at commit) replays the whole unit of work.
        var strategy = db.Database.CreateExecutionStrategy();
        var handled = await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear(); // each attempt starts clean: a failed attempt's entities must not leak into the retry
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
            if (!await deposits.TryClaimEventAsync(stripeEvent.Id, stripeEvent.Type, now, ct))
            {
                // C8 Lab 6: a seen payment event whose deposit is missing (a deleted row, found by reconciliation) is
                // processed again; the deposit's unique session key keeps it to one row.
                if (stripeEvent.Type != EventTypes.CheckoutSessionCompleted || await deposits.HasDepositAsync(session.Id, ct))
                {
                    // C8 Lab 5: a redelivery is also how a refund whose call failed gets finished, after this.
                    LogDuplicate(logger, stripeEvent.Id);
                    return false;
                }

                LogReplayRepair(logger, stripeEvent.Id, session.Id);
            }

            if (stripeEvent.Type == EventTypes.CheckoutSessionExpired)
            {
                // An abandoned session: record that this payment did not happen. The reservation's own hold is Sales' business.
                var expired = await deposits.RecordAsync(session.Id, reservationId, session.AmountTotal ?? 0, session.Currency ?? "",
                    DepositStatus.Expired, null, now, ct);
                await transaction.CommitAsync(ct);
                LogSessionExpired(logger, session.Id, expired.Status);
                return true;
            }

            var deposit = await deposits.RecordAsync(session.Id, reservationId, session.AmountTotal ?? 0, session.Currency ?? "",
                DepositStatus.Paid, session.PaymentIntentId, now, ct);
            if (!deposit.Recorded)
            {
                // Another event for this session (another instance, scenario D) already recorded it and decided.
                await transaction.CommitAsync(ct);
                LogSessionAlreadyRecorded(logger, session.Id, stripeEvent.Id);
                return true;
            }

            var confirmation = await confirmations.ConfirmAsync(reservationId, now, transaction.GetDbTransaction(), ct);
            // C8 Lab 6: Confirmed already and no other payment for it means this payment confirmed it (a replay): keep it.
            var ownConfirmation = confirmation == ConfirmationOutcome.AlreadyConfirmed
                && !await deposits.OtherPaidDepositExistsAsync(reservationId, session.Id, ct);
            if (confirmation is not (ConfirmationOutcome.Confirmed or ConfirmationOutcome.Reinstated) && !ownConfirmation)
            {
                // C8 Lab 5: the money arrived but there is no hold to put it against. Record the intent with the decision;
                // Stripe is called after the commit, never inside the transaction (Lab 4).
                await deposits.RecordRefundAsync(session.Id, reservationId, session.PaymentIntentId ?? "", session.AmountTotal ?? 0,
                    session.Currency ?? "", confirmation.ToString(), now, ct);
            }
            else
            {
                // C9 Lab 2: the deposit confirmed the reservation; DepositPaid joins this transaction through the outbox, so
                // the contract pack (Lab 3) is owed exactly when the confirmation commits. Unit from Sales' public queries.
                var unitId = (await reservations.FindForPaymentAsync(reservationId, ct))?.UnitId.Value;
                await OutboxWriter.AddAsync(db, "payments", OutboxMessage.Create(MessageTypes.DepositPaid, tenantId,
                    new DepositPaidMessage(tenantId, reservationGuid, unitId, session.AmountTotal ?? 0, session.Currency ?? "", session.Id, now), now), ct);
            }

            await transaction.CommitAsync(ct);
            LogDepositPaid(logger, session.Id, reservationGuid, confirmation);
            return true;
        }, cancellationToken);

        if (handled && stripeEvent.Type == EventTypes.CheckoutSessionCompleted)
        {
            // C9 Lab 5: paid (or refunded because the hold was gone): the expiry schedule has nothing left to do. After the
            // commit and best-effort; if it survives, the expiry handler finds the reservation no longer held.
            await schedules.DeleteExpiryAsync(reservationId, cancellationToken);
        }

        return await FinishRefundAsync(session.Id, deposits, gateway, logger, clock, cancellationToken) ? Results.Ok() : Results.StatusCode(StatusCodes.Status500InternalServerError);
    }

    /// <summary>
    /// C8 Lab 5: makes a refund the transaction recorded, or one an earlier delivery left pending. False if Stripe failed:
    /// the 500 makes Stripe redeliver the event, and the redelivery comes back here. The key <c>refund:{sessionId}</c> makes a
    /// repeated call (two instances, a call that succeeded but timed out) return the first refund.
    /// </summary>
    static async Task<bool> FinishRefundAsync(string sessionId, DepositRecords deposits, IPaymentGateway gateway, ILogger logger,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await deposits.PendingRefundAsync(sessionId, cancellationToken) is not { } pending)
        {
            return true;
        }

        try
        {
            var refundId = await gateway.RefundAsync(new RefundRequest(pending.SessionId, pending.PaymentIntentId, pending.AmountMinor), cancellationToken);
            await deposits.MarkRefundedAsync(sessionId, refundId, clock.GetUtcNow(), cancellationToken);
            LogRefunded(logger, sessionId, refundId);
            return true;
        }
        catch (StripeException e)
        {
            LogRefundFailed(logger, e, sessionId);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stripe event {EventId} already processed but session {SessionId} has no deposit: processing it again")]
    static partial void LogReplayRepair(ILogger logger, string eventId, string sessionId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Checkout Session {SessionId} already recorded (event {EventId}): acknowledged")]
    static partial void LogSessionAlreadyRecorded(ILogger logger, string sessionId, string eventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Late deposit for session {SessionId} refunded: {RefundId}")]
    static partial void LogRefunded(ILogger logger, string sessionId, string refundId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Refund for session {SessionId} failed; left pending for the redelivery")]
    static partial void LogRefundFailed(ILogger logger, Exception exception, string sessionId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stripe event {EventType} {EventId} is not a HomeBuild deposit session: ignored")]
    static partial void LogIgnored(ILogger logger, string eventType, string eventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stripe event {EventId} already processed: acknowledged")]
    static partial void LogDuplicate(ILogger logger, string eventId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Checkout Session {SessionId} expired; deposit status {Status}")]
    static partial void LogSessionExpired(ILogger logger, string sessionId, DepositStatus status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deposit paid for reservation {ReservationId} (session {SessionId}): {Outcome}")]
    static partial void LogDepositPaid(ILogger logger, string sessionId, Guid reservationId, ConfirmationOutcome outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stripe webhook rejected: {Reason}")]
    static partial void LogRejected(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Stripe webhook verified: {EventType} {EventId}")]
    static partial void LogVerified(ILogger logger, string eventType, string eventId);
}

internal sealed class WebhookLog;