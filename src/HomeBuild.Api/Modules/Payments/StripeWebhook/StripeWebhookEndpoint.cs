using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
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
        TenantContext tenant, PaymentsDbContext db, DepositRecords deposits, IReservationConfirmations confirmations,
        TimeProvider clock, CancellationToken cancellationToken)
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

        // The minimum, in one transaction: the event ID, the deposit and Sales' confirmation commit together or not at all.
        // C8 Lab 4: under the execution strategy, so a transient failure (even at commit) replays the whole unit of work.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear(); // each attempt starts clean: a failed attempt's entities must not leak into the retry
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
            if (!await deposits.TryClaimEventAsync(stripeEvent.Id, stripeEvent.Type, now, ct))
            {
                LogDuplicate(logger, stripeEvent.Id);
                return Results.Ok();
            }

            if (stripeEvent.Type == EventTypes.CheckoutSessionExpired)
            {
                // An abandoned session: record that this payment did not happen. The reservation's own hold is Sales' business.
                var outcome = await deposits.RecordAsync(session.Id, reservationId, session.AmountTotal ?? 0, session.Currency ?? "",
                    DepositStatus.Expired, now, ct);
                await transaction.CommitAsync(ct);
                LogSessionExpired(logger, session.Id, outcome);
                return Results.Ok();
            }

            await deposits.RecordAsync(session.Id, reservationId, session.AmountTotal ?? 0, session.Currency ?? "", DepositStatus.Paid, now, ct);
            var confirmation = await confirmations.ConfirmAsync(reservationId, now, transaction.GetDbTransaction(), ct);
            await transaction.CommitAsync(ct);
            LogDepositPaid(logger, session.Id, reservationGuid, confirmation);
            return Results.Ok();
        }, cancellationToken);
    }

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
