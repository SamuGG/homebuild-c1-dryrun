using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using HomeBuild.Api.Modules.Payments.Reconciliation;
using HomeBuild.Api.Tenancy;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C8 Lab 6: the reconciliation report against the stub Stripe, and the replay that repairs a missing deposit.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class ReconciliationTests(PostgresFixture postgres)
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";
    private const long Deposit = 100_000; // £1,000 in pence, as StripeWebhooks.SessionEvent sends it

    private static async Task<(ApiFactory Api, StubStripe Stripe)> NewApiAsync(PostgresFixture postgres)
    {
        var stripe = new StubStripe();
        var api = await postgres.NewApiAsync(b =>
        {
            stripe.Install(b);
            b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:WebhookSecret"] = StripeWebhooks.Secret }));
        });
        return (api, stripe);
    }

    private static async Task<Guid> ReserveAsync(ApiFactory api, string sub, CancellationToken cancellationToken)
    {
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", sub));
        using var response = await buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Created);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();
    }

    /// <summary>A paid session on both sides: Stripe lists it, and its webhook recorded the deposit.</summary>
    private static async Task<Guid> PaidAsync(ApiFactory api, StubStripe stripe, string sessionId, CancellationToken cancellationToken)
    {
        var reservation = await ReserveAsync(api, TestTokens.BuyerA, cancellationToken);
        stripe.AddPaidSession(sessionId, reservation, Tenants.Demo, Deposit);
        await Assert.That(await DeliverAsync(api, $"evt_{sessionId}", sessionId, reservation, cancellationToken)).IsEqualTo(HttpStatusCode.OK);
        return reservation;
    }

    private static async Task<HttpStatusCode> DeliverAsync(ApiFactory api, string eventId, string sessionId, Guid reservation, CancellationToken cancellationToken)
    {
        using var client = api.CreateClient();
        var payload = StripeWebhooks.SessionEvent(eventId, "checkout.session.completed", sessionId, reservation, Tenants.Demo);
        using var request = StripeWebhooks.Request(payload, StripeWebhooks.Sign(payload));
        using var response = await client.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }

    private static Task<ReconciliationReport> ReconcileAsync(ApiFactory api, CancellationToken cancellationToken) =>
        api.Services.GetRequiredService<Reconciler>().RunAsync(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), cancellationToken);

    private static async Task<string> SqlAsync(ApiFactory api, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync(cancellationToken))?.ToString() ?? "";
    }

    [Test]
    public async Task Matching_data_reports_zero_mismatches(CancellationToken cancellationToken)
    {
        var (api, stripe) = await NewApiAsync(postgres);
        using var _ = api;
        await PaidAsync(api, stripe, "cs_test_match", cancellationToken);

        var report = await ReconcileAsync(api, cancellationToken);

        Console.WriteLine($"MATCH sessions={report.StripeSessions} deposits={report.Deposits} mismatches={report.Mismatches.Count}");
        await Assert.That(report.StripeSessions).IsEqualTo(1);
        await Assert.That(report.Deposits).IsEqualTo(1);
        await Assert.That(report.Mismatches).IsEmpty();
    }

    [Test]
    public async Task Seeded_mismatch_is_reported(CancellationToken cancellationToken)
    {
        var (api, stripe) = await NewApiAsync(postgres);
        using var _ = api;
        var reservation = await PaidAsync(api, stripe, "cs_test_seeded", cancellationToken);
        await SqlAsync(api, "DELETE FROM payments.deposits WHERE session_id = 'cs_test_seeded'", cancellationToken);

        var report = await ReconcileAsync(api, cancellationToken);

        Console.WriteLine($"SEEDED {report.ToCsv().ReplaceLineEndings(" | ")}");
        var mismatch = await Assert.That(report.Mismatches).HasSingleItem();
        await Assert.That(mismatch!.Kind).IsEqualTo(MismatchKind.PaidNotRecorded);
        await Assert.That(mismatch.SessionId).IsEqualTo("cs_test_seeded");
        await Assert.That(mismatch.ReservationId).IsEqualTo(reservation);
        await Assert.That(mismatch.TenantId).IsEqualTo(Tenants.Demo);
    }

    [Test]
    public async Task Replayed_event_repairs_a_missing_deposit_without_refunding(CancellationToken cancellationToken)
    {
        var (api, stripe) = await NewApiAsync(postgres);
        using var _ = api;
        var reservation = await PaidAsync(api, stripe, "cs_test_replay", cancellationToken);
        await SqlAsync(api, "DELETE FROM payments.deposits WHERE session_id = 'cs_test_replay'", cancellationToken);

        // The same event ID again, as `stripe events resend` delivers it.
        var status = await DeliverAsync(api, "evt_cs_test_replay", "cs_test_replay", reservation, cancellationToken);

        var report = await ReconcileAsync(api, cancellationToken);
        Console.WriteLine($"REPLAY status={(int)status} deposits={await SqlAsync(api, "SELECT count(*) FROM payments.deposits", cancellationToken)} refunds={stripe.RefundsCreated} mismatches={report.Mismatches.Count}");
        await Assert.That(status).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(await SqlAsync(api, "SELECT status FROM payments.deposits WHERE session_id = 'cs_test_replay'", cancellationToken)).IsEqualTo("Paid");
        await Assert.That(stripe.RefundsCreated).IsEqualTo(0); // Confirmed by this same payment: not a second one
        await Assert.That(report.Mismatches).IsEmpty();
    }

    [Test]
    public async Task Every_other_mismatch_kind_is_reported(CancellationToken cancellationToken)
    {
        var (api, stripe) = await NewApiAsync(postgres);
        using var _ = api;
        // Amount differs: Stripe took £1,000, HomeBuild recorded £900.
        await PaidAsync(api, stripe, "cs_test_amount", cancellationToken);
        await SqlAsync(api, "UPDATE payments.deposits SET amount_minor = 90000 WHERE session_id = 'cs_test_amount'", cancellationToken);
        await SqlAsync(api, "UPDATE sales.reservations SET state = 'Cancelled|2026-12-05T00:00:00+00:00'", cancellationToken);
        await SqlAsync(api, $"UPDATE sales.units SET status = 'Available' WHERE id = '{Plot2}'", cancellationToken);
        // Recorded but not paid: a deposit Stripe has never seen.
        var ghost = await ReserveAsync(api, TestTokens.OtherBuyer, cancellationToken);
        await Assert.That(await DeliverAsync(api, "evt_ghost", "cs_test_ghost", ghost, cancellationToken)).IsEqualTo(HttpStatusCode.OK);
        // Refund made in the Stripe dashboard only, and a refund HomeBuild recorded that Stripe never made.
        stripe.AddRefund("re_dashboard", "pi_cs_test_amount", 100_000);
        await SqlAsync(api, $"""
            INSERT INTO payments.refunds (session_id, reservation_id, payment_intent_id, amount_minor, currency, reason, status, requested_at, tenant_id)
            VALUES ('cs_test_ghost', '{ghost}', 'pi_cs_test_ghost', 100000, 'gbp', 'UnitTaken', 'Succeeded', now(), '{Tenants.Demo}')
            """, cancellationToken);

        var report = await ReconcileAsync(api, cancellationToken);

        Console.WriteLine($"KINDS {report.ToCsv().ReplaceLineEndings(" | ")}");
        await Assert.That(report.Mismatches.Select(m => (m.Kind, m.SessionId))).IsEquivalentTo([
            (MismatchKind.AmountDiffers, "cs_test_amount"),
            (MismatchKind.RefundMissingInHomeBuild, "cs_test_amount"),
            (MismatchKind.RecordedNotPaid, "cs_test_ghost"),
            (MismatchKind.RefundMissingInStripe, "cs_test_ghost"),
        ]);
    }
}