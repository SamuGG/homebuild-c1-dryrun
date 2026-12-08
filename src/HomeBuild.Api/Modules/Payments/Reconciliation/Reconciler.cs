using System.Globalization;
using System.Net;
using System.Text;

using HomeBuild.Api.Tenancy;
using HomeBuild.Payments.Infrastructure;

using Microsoft.EntityFrameworkCore;

using Stripe;
using Stripe.Checkout;

namespace HomeBuild.Api.Modules.Payments.Reconciliation;

/// <summary>C8 Lab 6: the ways HomeBuild and Stripe can disagree about a deposit.</summary>
public enum MismatchKind
{
    /// <summary>Stripe has a paid session; HomeBuild has no paid deposit for it (a lost webhook, a deleted row).</summary>
    PaidNotRecorded,

    /// <summary>HomeBuild has a paid deposit; Stripe has no paid session for it.</summary>
    RecordedNotPaid,

    /// <summary>Both have it, for different amounts or currencies.</summary>
    AmountDiffers,

    /// <summary>Stripe refunded a HomeBuild payment; HomeBuild has no completed refund for it (a manual dashboard refund).</summary>
    RefundMissingInHomeBuild,

    /// <summary>HomeBuild owes or recorded a refund; Stripe has none (a call that never succeeded).</summary>
    RefundMissingInStripe,
}

public sealed record Mismatch(MismatchKind Kind, string SessionId, Guid? TenantId, Guid? ReservationId, string? Stripe, string? HomeBuild);

public sealed record ReconciliationReport(DateTimeOffset From, DateTimeOffset To, int StripeSessions, int StripeRefunds, int Deposits, int Refunds, IReadOnlyList<Mismatch> Mismatches)
{
    public int Count(MismatchKind kind) => Mismatches.Count(m => m.Kind == kind);

    public string ToCsv()
    {
        var csv = new StringBuilder("kind,session_id,tenant_id,reservation_id,stripe,homebuild\n");
        foreach (var m in Mismatches.OrderBy(m => m.Kind).ThenBy(m => m.SessionId, StringComparer.Ordinal))
        {
            csv.Append(CultureInfo.InvariantCulture, $"{m.Kind},{Field(m.SessionId)},{m.TenantId},{m.ReservationId},{Field(m.Stripe)},{Field(m.HomeBuild)}\n");
        }

        return csv.ToString();
    }

    private static string Field(string? value) =>
        value is null ? "" : value.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
}

/// <summary>
/// C8 Lab 6: compares Stripe's Checkout Sessions and refunds in a window with HomeBuild's deposits and refunds. Read-only on
/// both sides. HomeBuild's rows are read tenant by tenant under row-level security as <c>homebuild_app</c>: the tenants come
/// from the memberships and from Stripe's own metadata, so a tenant with a payment but no members still gets checked.
/// </summary>
public sealed class Reconciler(IStripeClient stripe, IServiceScopeFactory scopes)
{
    public async Task<ReconciliationReport> RunAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        // Stripe's side of the window. Only HomeBuild's sessions carry tenant_id metadata; anything else on the account is ignored.
        var created = new DateRangeOptions { GreaterThanOrEqual = from.UtcDateTime, LessThan = to.UtcDateTime };
        var sessions = new Dictionary<string, Session>(StringComparer.Ordinal);
        await foreach (var s in new SessionService(stripe).ListAutoPagingAsync(new SessionListOptions { Created = created, Limit = 100 }, cancellationToken: cancellationToken))
        {
            if (TenantOf(s) is not null)
            {
                sessions[s.Id] = s;
            }
        }

        // Refunds in the window, mapped back to their session through the payment intent.
        var stripeRefunds = new Dictionary<string, List<Refund>>(StringComparer.Ordinal); // by session
        var byIntent = sessions.Values.Where(s => s.PaymentIntentId is not null).ToDictionary(s => s.PaymentIntentId!, StringComparer.Ordinal);
        var refundCount = 0;
        await foreach (var r in new RefundService(stripe).ListAutoPagingAsync(new RefundListOptions { Created = created, Limit = 100 }, cancellationToken: cancellationToken))
        {
            if (r.PaymentIntentId is null)
            {
                continue;
            }

            if (!byIntent.TryGetValue(r.PaymentIntentId, out var session))
            {
                // A refund in the window for a payment made before it.
                session = (await new SessionService(stripe).ListAsync(new SessionListOptions { PaymentIntent = r.PaymentIntentId }, cancellationToken: cancellationToken)).Data
                    .FirstOrDefault(s => TenantOf(s) is not null);
                if (session is null)
                {
                    continue; // not a HomeBuild payment
                }

                byIntent[r.PaymentIntentId] = session;
                sessions.TryAdd(session.Id, session);
            }

            refundCount++;
            (stripeRefunds.TryGetValue(session.Id, out var list) ? list : stripeRefunds[session.Id] = []).Add(r);
        }

        var tenants = new HashSet<Guid>(sessions.Values.Select(s => TenantOf(s)!.Value));
        await using (var scope = scopes.CreateAsyncScope())
        {
            var tenancy = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
            tenants.UnionWith(await tenancy.Memberships.AsNoTracking().Select(m => m.TenantId).Distinct().ToListAsync(cancellationToken));
        }

        var mismatches = new List<Mismatch>();
        int depositCount = 0, ledgerRefundCount = 0;
        foreach (var tenant in tenants.Order())
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = tenant;
            var reads = scope.ServiceProvider.GetRequiredService<LedgerReads>();
            var mine = sessions.Values.Where(s => TenantOf(s) == tenant).ToList();
            var ids = mine.Select(s => s.Id).ToList();
            var deposits = (await reads.DepositsAsync(from, to, ids, cancellationToken)).ToDictionary(d => d.SessionId, StringComparer.Ordinal);
            var refunds = (await reads.RefundsAsync(from, to, ids, cancellationToken)).ToDictionary(r => r.SessionId, StringComparer.Ordinal);
            depositCount += deposits.Count;
            ledgerRefundCount += refunds.Count;

            foreach (var s in mine.Where(s => s.PaymentStatus == "paid"))
            {
                var reservation = Guid.TryParse(s.ClientReferenceId, out var g) ? g : (Guid?)null;
                if (!deposits.TryGetValue(s.Id, out var d) || d.Status != DepositStatus.Paid)
                {
                    mismatches.Add(new(MismatchKind.PaidNotRecorded, s.Id, tenant, reservation, Money(s.AmountTotal, s.Currency), d is null ? null : d.Status.ToString()));
                }
                else if (d.AmountMinor != s.AmountTotal || !string.Equals(d.Currency, s.Currency, StringComparison.OrdinalIgnoreCase))
                {
                    mismatches.Add(new(MismatchKind.AmountDiffers, s.Id, tenant, d.ReservationId, Money(s.AmountTotal, s.Currency), Money(d.AmountMinor, d.Currency)));
                }
            }

            foreach (var d in deposits.Values.Where(d => d.Status == DepositStatus.Paid))
            {
                var s = sessions.GetValueOrDefault(d.SessionId) ?? await RetrieveAsync(d.SessionId, cancellationToken);
                if (s is null || s.PaymentStatus != "paid")
                {
                    mismatches.Add(new(MismatchKind.RecordedNotPaid, d.SessionId, tenant, d.ReservationId, s is null ? "no such session" : s.PaymentStatus, Money(d.AmountMinor, d.Currency)));
                }
            }

            foreach (var (sessionId, made) in stripeRefunds.Where(p => ids.Contains(p.Key)))
            {
                if (!refunds.TryGetValue(sessionId, out var r) || r.Status != RefundStatus.Succeeded)
                {
                    mismatches.Add(new(MismatchKind.RefundMissingInHomeBuild, sessionId, tenant, r?.ReservationId,
                        string.Join(' ', made.Select(x => $"{x.Id} {Money(x.Amount, x.Currency)}")), r is null ? null : r.Status.ToString()));
                }
            }

            foreach (var r in refunds.Values)
            {
                if (stripeRefunds.ContainsKey(r.SessionId))
                {
                    continue;
                }

                if (!await StripeHasRefundAsync(r.PaymentIntentId, cancellationToken))
                {
                    mismatches.Add(new(MismatchKind.RefundMissingInStripe, r.SessionId, tenant, r.ReservationId, null, $"{r.Status} {r.AmountMinor}"));
                }
            }
        }

        return new ReconciliationReport(from, to, sessions.Count, refundCount, depositCount, ledgerRefundCount, mismatches);
    }

    /// <summary>A refund outside the window counts; a payment intent Stripe doesn't know (404) has none.</summary>
    private async Task<bool> StripeHasRefundAsync(string paymentIntentId, CancellationToken cancellationToken)
    {
        try
        {
            return (await new RefundService(stripe).ListAsync(new RefundListOptions { PaymentIntent = paymentIntentId }, cancellationToken: cancellationToken)).Data.Count > 0;
        }
        catch (StripeException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    private async Task<Session?> RetrieveAsync(string sessionId, CancellationToken cancellationToken)
    {
        try
        {
            return await new SessionService(stripe).GetAsync(sessionId, cancellationToken: cancellationToken);
        }
        catch (StripeException e) when (e.HttpStatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private static Guid? TenantOf(Session s) =>
        s.Metadata is not null && s.Metadata.TryGetValue("tenant_id", out var t) && Guid.TryParse(t, out var g) ? g : null;

    private static string Money(long? minor, string? currency) => $"{minor ?? 0} {currency}";
}