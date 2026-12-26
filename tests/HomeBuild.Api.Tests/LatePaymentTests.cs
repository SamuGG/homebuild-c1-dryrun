using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>Late payments and concurrent webhooks, decided from current state.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class LatePaymentTests(PostgresFixture postgres)
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";

    private static void Configure(IWebHostBuilder b, StubStripe stripe)
    {
        stripe.Install(b);
        b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:WebhookSecret"] = StripeWebhooks.Secret }));
    }

    private static async Task<Guid> ReserveAsync(ApiFactory api, string sub, CancellationToken cancellationToken)
    {
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", sub));
        using var response = await buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Created);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();
    }

    /// <summary>The hold passes: the expiry handler runs as if eight days later (reconciliation's overdue pass).</summary>
    private static async Task ExpireHoldsAsync(ApiFactory api, CancellationToken cancellationToken)
    {
        await using var scope = api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = Tenants.Demo;
        await scope.ServiceProvider.GetRequiredService<ReservationExpiry>().ExpireOverdueAsync(Tenants.Demo, DateTimeOffset.UtcNow.AddDays(8), cancellationToken);
    }

    private static async Task<HttpStatusCode> PayAsync(ApiFactory api, string eventId, string sessionId, Guid reservation, CancellationToken cancellationToken)
    {
        using var stripe = api.CreateClient();
        stripe.DefaultRequestHeaders.Authorization = null;
        var payload = StripeWebhooks.SessionEvent(eventId, "checkout.session.completed", sessionId, reservation, Tenants.Demo);
        using var request = StripeWebhooks.Request(payload, StripeWebhooks.Sign(payload));
        using var response = await stripe.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }

    private static async Task<string> SqlAsync(ApiFactory api, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync(cancellationToken))?.ToString() ?? "";
    }

    private static Task<string> StateAsync(ApiFactory api, Guid reservation, CancellationToken cancellationToken) =>
        SqlAsync(api, $"SELECT split_part(state, '|', 1) FROM sales.reservations WHERE id = '{reservation}'", cancellationToken);

    [Test]
    public async Task Paid_after_expiry_when_unit_taken_is_refunded(CancellationToken cancellationToken)
    {
        // Scenario B.
        var stripe = new StubStripe();
        using var api = await postgres.NewApiAsync(b => Configure(b, stripe));
        var late = await ReserveAsync(api, TestTokens.BuyerA, cancellationToken);
        await ExpireHoldsAsync(api, cancellationToken);
        var other = await ReserveAsync(api, TestTokens.OtherBuyer, cancellationToken);

        var status = await PayAsync(api, "evt_late_b", "cs_test_late_b", late, cancellationToken);

        Console.WriteLine($"B status={(int)status} late={await StateAsync(api, late, cancellationToken)} other={await StateAsync(api, other, cancellationToken)} refunds={stripe.RefundsCreated} deposits={await SqlAsync(api, "SELECT string_agg(session_id || '=' || status, ',') FROM payments.deposits", cancellationToken)}");
        await Assert.That(status).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(await StateAsync(api, other, cancellationToken)).IsEqualTo("Held");
        await Assert.That(await StateAsync(api, late, cancellationToken)).IsEqualTo("Expired");
        await Assert.That(stripe.RefundsCreated).IsEqualTo(1);
        await Assert.That(stripe.Requests.Single(r => r.Path == "/v1/refunds").IdempotencyKey).IsEqualTo("refund:cs_test_late_b");
        await Assert.That(await SqlAsync(api, "SELECT status FROM payments.refunds WHERE session_id = 'cs_test_late_b'", cancellationToken)).IsEqualTo("Succeeded");

        // The late buyer sees why in My Home; the buyer who holds the plot sees nothing about it.
        await Assert.That(await NoticeAsync(api, TestTokens.BuyerA, late, cancellationToken)).StartsWith("Your deposit of £1,000 arrived").And.Contains("refunded it");
        await Assert.That(await NoticeAsync(api, TestTokens.OtherBuyer, other, cancellationToken)).IsNull();
    }

    private static async Task<string?> NoticeAsync(ApiFactory api, string sub, Guid reservation, CancellationToken cancellationToken)
    {
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", sub));
        var homes = JsonElement.Parse(await buyer.GetStringAsync("/v2/me/progress", cancellationToken));
        var home = homes.EnumerateArray().Single(h => h.GetProperty("reservationId").GetGuid() == reservation);
        return home.TryGetProperty("paymentNotice", out var notice) ? notice.GetString() : null;
    }

    [Test]
    public async Task Failed_refund_call_is_finished_by_a_redelivered_event(CancellationToken cancellationToken)
    {
        // Scenario B, with Stripe down for the whole first delivery: the intent is recorded, the redelivery finishes it.
        // Stripe.net retries a 500 itself with the same key (MaxNetworkRetries), so one failure would never reach the handler.
        var stripe = new StubStripe { FailRefunds = int.MaxValue };
        using var api = await postgres.NewApiAsync(b => Configure(b, stripe));
        var late = await ReserveAsync(api, TestTokens.BuyerA, cancellationToken);
        await ExpireHoldsAsync(api, cancellationToken);
        await ReserveAsync(api, TestTokens.OtherBuyer, cancellationToken);

        var first = await PayAsync(api, "evt_late_retry", "cs_test_late_retry", late, cancellationToken);
        var pending = await SqlAsync(api, "SELECT status FROM payments.refunds", cancellationToken);
        stripe.FailRefunds = 0; // Stripe is back
        var redelivered = await PayAsync(api, "evt_late_retry", "cs_test_late_retry", late, cancellationToken);

        Console.WriteLine($"B-retry first={(int)first} pending={pending} redelivered={(int)redelivered} now={await SqlAsync(api, "SELECT status FROM payments.refunds", cancellationToken)} refundCalls={stripe.RefundForms.Count()} refunds={stripe.RefundsCreated}");
        await Assert.That(first).IsEqualTo(HttpStatusCode.InternalServerError); // so Stripe redelivers
        await Assert.That(pending).IsEqualTo("Pending");
        await Assert.That(redelivered).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(await SqlAsync(api, "SELECT status FROM payments.refunds", cancellationToken)).IsEqualTo("Succeeded");
        await Assert.That(stripe.RefundsCreated).IsEqualTo(1);
    }

    [Test]
    public async Task Paid_after_expiry_when_unit_free_is_reheld_and_confirmed(CancellationToken cancellationToken)
    {
        // Scenario C.
        var stripe = new StubStripe();
        using var api = await postgres.NewApiAsync(b => Configure(b, stripe));
        var late = await ReserveAsync(api, TestTokens.BuyerA, cancellationToken);
        await ExpireHoldsAsync(api, cancellationToken);

        var status = await PayAsync(api, "evt_late_c", "cs_test_late_c", late, cancellationToken);

        Console.WriteLine($"C status={(int)status} late={await StateAsync(api, late, cancellationToken)} unit={await SqlAsync(api, $"SELECT status FROM sales.units WHERE id = '{Plot2}'", cancellationToken)} refunds={stripe.RefundsCreated}");
        await Assert.That(await StateAsync(api, late, cancellationToken)).IsEqualTo("Confirmed");
        await Assert.That(await SqlAsync(api, $"SELECT status FROM sales.units WHERE id = '{Plot2}'", cancellationToken)).IsEqualTo("Reserved");
        await Assert.That(stripe.RefundsCreated).IsEqualTo(0);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Concurrent_webhooks_for_one_session_record_one_deposit(bool sameEventId, CancellationToken cancellationToken)
    {
        // Scenario D: two instances over one database, both deliveries at once.
        var database = await postgres.NewDatabaseAsync();
        var app = await postgres.AppConnectionStringAsync(database);
        var stripe = new StubStripe();
        using var first = new ApiFactory(database, app, b => Configure(b, stripe));
        using var second = new ApiFactory(database, app, b => Configure(b, stripe));
        var reservation = await ReserveAsync(first, TestTokens.BuyerA, cancellationToken);

        var codes = await Task.WhenAll(
            PayAsync(first, "evt_d_1", "cs_test_d", reservation, cancellationToken),
            PayAsync(second, sameEventId ? "evt_d_1" : "evt_d_2", "cs_test_d", reservation, cancellationToken));

        var deposits = await SqlAsync(first, "SELECT count(*) FROM payments.deposits", cancellationToken);
        Console.WriteLine($"D sameEventId={sameEventId} codes={string.Join(",", codes.Select(c => (int)c))} deposits={deposits} state={await StateAsync(first, reservation, cancellationToken)} refunds={stripe.RefundsCreated}");
        await Assert.That(deposits).IsEqualTo("1");
        await Assert.That(await StateAsync(first, reservation, cancellationToken)).IsEqualTo("Confirmed");
        await Assert.That(stripe.RefundsCreated).IsEqualTo(0);
        await Assert.That(codes.All(c => c == HttpStatusCode.OK)).IsTrue();
    }

    [Test]
    public async Task Two_sessions_paid_for_one_reservation_confirm_once_and_refund_the_other(CancellationToken cancellationToken)
    {
        // Scenario D's neighbour (two checkout tabs), with the Break's 500 ms window between reading the reservation and
        // saving it. The reservation row lock is the guard: without it both read Held and both deposits are kept.
        var database = await postgres.NewDatabaseAsync();
        var app = await postgres.AppConnectionStringAsync(database);
        var stripe = new StubStripe();
        void Slow(IWebHostBuilder b)
        {
            Configure(b, stripe);
            b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Diagnostics:RaceWindowMs"] = "500" }));
        }

        using var first = new ApiFactory(database, app, Slow);
        using var second = new ApiFactory(database, app, Slow);
        var reservation = await ReserveAsync(first, TestTokens.BuyerA, cancellationToken);

        var codes = await Task.WhenAll(
            PayAsync(first, "evt_tabs_1", "cs_test_tab_1", reservation, cancellationToken),
            PayAsync(second, "evt_tabs_2", "cs_test_tab_2", reservation, cancellationToken));

        var refunds = await SqlAsync(first, "SELECT count(*) FROM payments.refunds WHERE status = 'Succeeded'", cancellationToken);
        Console.WriteLine($"D-tabs codes={string.Join(",", codes.Select(c => (int)c))} deposits={await SqlAsync(first, "SELECT count(*) FROM payments.deposits", cancellationToken)} refunds={refunds} stripeRefunds={stripe.RefundsCreated} state={await StateAsync(first, reservation, cancellationToken)}");
        await Assert.That(codes.All(c => c == HttpStatusCode.OK)).IsTrue();
        await Assert.That(await StateAsync(first, reservation, cancellationToken)).IsEqualTo("Confirmed");
        await Assert.That(refunds).IsEqualTo("1");
        await Assert.That(stripe.RefundsCreated).IsEqualTo(1);
    }
}