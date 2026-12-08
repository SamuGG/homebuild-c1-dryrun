using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using HomeBuild.Api.Modules.Extras;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain.Construction;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C10 Lab 2: a basket of extras at snapshot prices, revalidated at Checkout and at payment, paid through Stripe Checkout.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class BasketTests(PostgresFixture postgres)
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";
    private static readonly Guid KitchenPremium = Guid.Parse("0199a4f0-0000-7000-800a-000000000001"); // 4,500: Frame → FirstFix, group kitchen
    private static readonly Guid KitchenDesigner = Guid.Parse("0199a4f0-0000-7000-800a-000000000002"); // 8,200: Frame → FirstFix, group kitchen
    private static readonly Guid OakFlooring = Guid.Parse("0199a4f0-0000-7000-800a-000000000003"); // 3,100: Frame → Plastering

    private sealed record Home(ApiFactory Api, StubStripe Stripe, HttpClient Buyer, Guid Reservation) : IDisposable
    {
        public void Dispose()
        {
            Buyer.Dispose();
            Api.Dispose();
        }
    }

    /// <summary>Buyer A holds Plot 2; Extras has seen its roof completed, so both kitchens, flooring and more are open.</summary>
    private async Task<Home> HomeWithRoofAsync(CancellationToken cancellationToken, bool relay = false)
    {
        var stripe = new StubStripe();
        var api = await postgres.NewApiAsync(b =>
        {
            stripe.Install(b);
            b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:WebhookSecret"] = StripeWebhooks.Secret }));
            if (relay)
            {
                OutboxTests.RelayOn(b);
            }
        });
        var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.BuyerA));
        using var reserved = await buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        await Assert.That(reserved.StatusCode).IsEqualTo(HttpStatusCode.Created);
        var reservation = JsonElement.Parse(await reserved.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();
        await MilestoneAsync(api, Milestone.Roof, 3, cancellationToken);
        return new Home(api, stripe, buyer, reservation);
    }

    private static async Task MilestoneAsync(ApiFactory api, Milestone milestone, long version, CancellationToken cancellationToken) =>
        await api.Services.GetRequiredService<ExtrasConsumer>().ProcessAsync(ExtrasTests.Completed(Plot2, milestone, version), cancellationToken);

    private static async Task<HttpResponseMessage> AddAsync(Home home, Guid extra, CancellationToken cancellationToken) =>
        await home.Buyer.PostAsJsonAsync($"/v2/reservations/{home.Reservation}/basket/items", new { extraId = extra }, cancellationToken);

    private static async Task<JsonElement> BasketAsync(Home home, CancellationToken cancellationToken) =>
        JsonElement.Parse(await home.Buyer.GetStringAsync($"/v2/reservations/{home.Reservation}/basket", cancellationToken));

    private static async Task<HttpResponseMessage> CheckoutAsync(Home home, CancellationToken cancellationToken) =>
        await home.Buyer.PostAsync($"/v2/reservations/{home.Reservation}/basket/checkout", null, cancellationToken);

    /// <summary>Stripe's <c>checkout.session.*</c> event for the basket's current session, signed like Stripe signs it.</summary>
    private static async Task<HttpStatusCode> WebhookAsync(Home home, string eventId, string type, string sessionId, Guid basketId, long amountMinor, CancellationToken cancellationToken)
    {
        var payload = JsonNode.Parse(StripeWebhooks.SessionEvent(eventId, type, sessionId, basketId, Tenants.Demo, amountMinor))!;
        var metadata = payload["data"]!["object"]!["metadata"]!.AsObject();
        metadata.Remove("reservation_id");
        metadata["kind"] = "extras";
        metadata["basket_id"] = basketId.ToString();
        var json = payload.ToJsonString();
        using var stripe = home.Api.CreateClient();
        using var request = StripeWebhooks.Request(json, StripeWebhooks.Sign(json));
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

    /// <summary>Adds the extras, starts Checkout and returns the basket's ID and the session Stripe (the stub) created.</summary>
    private static async Task<(Guid Basket, string Session)> CheckoutWithAsync(Home home, CancellationToken cancellationToken, params Guid[] extras)
    {
        foreach (var extra in extras)
        {
            using var added = await AddAsync(home, extra, cancellationToken);
            await Assert.That(added.StatusCode).IsEqualTo(HttpStatusCode.OK);
        }

        using var checkout = await CheckoutAsync(home, cancellationToken);
        await Assert.That(checkout.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var basket = await BasketAsync(home, cancellationToken);
        var session = await SqlAsync(home.Api, $"SELECT session_id FROM extras.baskets WHERE id = '{basket.GetProperty("id").GetGuid()}'", cancellationToken);
        return (basket.GetProperty("id").GetGuid(), session);
    }

    [Test]
    public async Task Price_change_after_adding_does_not_change_order_total(CancellationToken cancellationToken)
    {
        using var home = await HomeWithRoofAsync(cancellationToken);
        using (await AddAsync(home, KitchenPremium, cancellationToken))
        using (await AddAsync(home, OakFlooring, cancellationToken))
        {
        }

        // Staff put the premium kitchen up after the buyer added it.
        await SqlAsync(home.Api, $"UPDATE extras.extra_definitions SET price = 5200 WHERE id = '{KitchenPremium}'", cancellationToken);
        var (basketId, session) = await CheckoutWithAsync(home, cancellationToken);

        // The Checkout page shows two lines at the snapshot prices, in pence.
        var form = home.Stripe.Requests.Single(r => r.Path == "/v1/checkout/sessions").Form;
        var lines = Enumerable.Range(0, 2).Select(i => $"{form[$"line_items[{i}][price_data][product_data][name]"]}={form[$"line_items[{i}][price_data][unit_amount]"]}").ToList();
        Console.WriteLine($"LINES {string.Join(", ", lines)} metadata kind={form["metadata[kind]"]}");
        await Assert.That(lines).IsEquivalentTo(["Kitchen upgrade: premium=450000", "Oak flooring=310000"]);

        await Assert.That(await WebhookAsync(home, "evt_price", "checkout.session.completed", session, basketId, 760_000, cancellationToken)).IsEqualTo(HttpStatusCode.OK);
        var recorded = await SqlAsync(home.Api, $"SELECT string_agg(name || '=' || unit_price, ', ' ORDER BY name) || ' total=' || (SELECT amount_minor FROM extras.orders WHERE session_id = '{session}') FROM extras.order_lines WHERE session_id = '{session}'", cancellationToken);
        Console.WriteLine($"ORDER {recorded}");
        await Assert.That(recorded).IsEqualTo("Kitchen upgrade: premium=4500.00, Oak flooring=3100.00 total=760000");
        await Assert.That((await BasketAsync(home, cancellationToken)).GetProperty("state").GetString()).IsEqualTo("Paid");
    }

    [Test]
    public async Task Extra_closed_before_payment_refunds_the_basket(CancellationToken cancellationToken)
    {
        using var home = await HomeWithRoofAsync(cancellationToken);
        var (basketId, session) = await CheckoutWithAsync(home, cancellationToken, KitchenPremium, OakFlooring);

        // First fix completes while the Checkout page is open: the kitchen closes.
        await MilestoneAsync(home.Api, Milestone.FirstFix, 4, cancellationToken);
        var status = await WebhookAsync(home, "evt_closed", "checkout.session.completed", session, basketId, 760_000, cancellationToken);

        var basket = await BasketAsync(home, cancellationToken);
        var order = await SqlAsync(home.Api, $"SELECT status || ' ' || coalesce(refund_id, '-') FROM extras.orders WHERE session_id = '{session}'", cancellationToken);
        var refund = home.Stripe.RefundForms.Single();
        Console.WriteLine($"CLOSED status={(int)status} basket={basket.GetProperty("state").GetString()} notice=\"{basket.GetProperty("notice").GetString()}\" order={order} refund amount={refund["amount"]} pi={refund["payment_intent"]}");
        await Assert.That(status).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(basket.GetProperty("state").GetString()).IsEqualTo("Open");
        await Assert.That(basket.GetProperty("notice").GetString()).Contains("Kitchen upgrade: premium is no longer available");
        await Assert.That(order).StartsWith("Refunded re_");
        await Assert.That(refund["amount"]).IsEqualTo("760000"); // the whole basket, no per-line refunds
        await Assert.That(await SqlAsync(home.Api, "SELECT count(*) FROM extras.outbox_messages WHERE type = 'ExtrasPaid'", cancellationToken)).IsEqualTo("0");
    }

    [Test]
    public async Task Conflicting_extras_rejected_at_add_and_at_payment(CancellationToken cancellationToken)
    {
        using var home = await HomeWithRoofAsync(cancellationToken);
        using (await AddAsync(home, KitchenPremium, cancellationToken))
        {
        }

        using var atAdd = await AddAsync(home, KitchenDesigner, cancellationToken);
        var addProblem = JsonElement.Parse(await atAdd.Content.ReadAsStringAsync(cancellationToken)).GetProperty("detail").GetString();
        await Assert.That(atAdd.StatusCode).IsEqualTo(HttpStatusCode.Conflict);

        var (basketId, session) = await CheckoutWithAsync(home, cancellationToken);
        // While the page is open the home buys the designer kitchen another way (a sales agent's order, recorded directly).
        await SqlAsync(home.Api, $"""
            INSERT INTO extras.orders (session_id, basket_id, unit_id, status, amount_minor, currency, payment_intent_id, recorded_at, tenant_id)
              VALUES ('cs_offline', gen_random_uuid(), '{Plot2}', 'Paid', 820000, 'GBP', 'pi_offline', now(), '{Tenants.Demo}');
            INSERT INTO extras.order_lines (session_id, extra_id, name, quantity, unit_price, tenant_id)
              VALUES ('cs_offline', '{KitchenDesigner}', 'Kitchen upgrade: designer', 1, 8200, '{Tenants.Demo}');
            """, cancellationToken);
        var status = await WebhookAsync(home, "evt_conflict", "checkout.session.completed", session, basketId, 450_000, cancellationToken);

        var basket = await BasketAsync(home, cancellationToken);
        Console.WriteLine($"CONFLICT add={(int)atAdd.StatusCode} \"{addProblem}\" | payment status={(int)status} basket={basket.GetProperty("state").GetString()} notice=\"{basket.GetProperty("notice").GetString()}\" refunds={home.Stripe.RefundsCreated}");
        await Assert.That(addProblem).IsEqualTo("Kitchen upgrade: designer can't be chosen with Kitchen upgrade: premium.");
        await Assert.That(basket.GetProperty("state").GetString()).IsEqualTo("Open");
        await Assert.That(basket.GetProperty("notice").GetString()).Contains("can't be chosen with Kitchen upgrade: designer");
        await Assert.That(home.Stripe.RefundsCreated).IsEqualTo(1);
    }

    [Test]
    public async Task Duplicate_payment_webhook_records_one_order(CancellationToken cancellationToken)
    {
        using var home = await HomeWithRoofAsync(cancellationToken);
        var (basketId, session) = await CheckoutWithAsync(home, cancellationToken, OakFlooring);

        HttpStatusCode[] statuses =
        [
            await WebhookAsync(home, "evt_dup", "checkout.session.completed", session, basketId, 310_000, cancellationToken),
            await WebhookAsync(home, "evt_dup", "checkout.session.completed", session, basketId, 310_000, cancellationToken), // redelivery
            await WebhookAsync(home, "evt_dup_2", "checkout.session.completed", session, basketId, 310_000, cancellationToken), // another event, same session
        ];
        // And two at once.
        var concurrent = await Task.WhenAll(
            WebhookAsync(home, "evt_dup_3", "checkout.session.completed", session, basketId, 310_000, cancellationToken),
            WebhookAsync(home, "evt_dup_4", "checkout.session.completed", session, basketId, 310_000, cancellationToken));

        var orders = await SqlAsync(home.Api, "SELECT count(*) || ' ' || string_agg(status, ',') FROM extras.orders", cancellationToken);
        var paid = await SqlAsync(home.Api, "SELECT count(*) FROM extras.outbox_messages WHERE type = 'ExtrasPaid'", cancellationToken);
        Console.WriteLine($"DUPLICATE statuses={string.Join(",", statuses.Concat(concurrent).Select(s => (int)s))} orders={orders} extrasPaid={paid} refunds={home.Stripe.RefundsCreated}");
        await Assert.That(statuses.Concat(concurrent)).All(s => s == HttpStatusCode.OK);
        await Assert.That(orders).IsEqualTo("1 Paid");
        await Assert.That(paid).IsEqualTo("1");
        await Assert.That(home.Stripe.RefundsCreated).IsEqualTo(0);
    }

    [Test]
    public async Task Deposit_sessions_still_confirm_reservations(CancellationToken cancellationToken)
    {
        // C8's path beside the new one: a deposit session (no kind) still confirms the reservation and refunds nothing.
        using var home = await HomeWithRoofAsync(cancellationToken);
        var payload = StripeWebhooks.SessionEvent("evt_deposit", "checkout.session.completed", "cs_test_deposit", home.Reservation, Tenants.Demo);
        using var stripe = home.Api.CreateClient();
        using var request = StripeWebhooks.Request(payload, StripeWebhooks.Sign(payload));
        using var response = await stripe.SendAsync(request, cancellationToken);
        var state = await SqlAsync(home.Api, $"SELECT split_part(state, '|', 1) FROM sales.reservations WHERE id = '{home.Reservation}'", cancellationToken);
        Console.WriteLine($"DEPOSIT status={(int)response.StatusCode} reservation={state} extrasOrders={await SqlAsync(home.Api, "SELECT count(*) FROM extras.orders", cancellationToken)}");
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(state).IsEqualTo("Confirmed");
    }

    [Test]
    public async Task My_home_shows_confirming_until_the_webhook_is_processed(CancellationToken cancellationToken)
    {
        using var home = await HomeWithRoofAsync(cancellationToken, relay: true);
        var (basketId, session) = await CheckoutWithAsync(home, cancellationToken, OakFlooring);

        // The buyer is back from Stripe's page (success URL) before the webhook: still Confirming, never Paid early.
        var before = (await BasketAsync(home, cancellationToken)).GetProperty("state").GetString();
        using var change = await AddAsync(home, KitchenPremium, cancellationToken); // can't change while confirming
        // Checkout again while Confirming: the same page, no second session.
        using var again = await CheckoutAsync(home, cancellationToken);
        await WebhookAsync(home, "evt_confirming", "checkout.session.completed", session, basketId, 310_000, cancellationToken);
        var after = await BasketAsync(home, cancellationToken);

        // The buyer is told through the notifications function's queue.
        var bus = home.Api.Services.GetRequiredService<InMemoryMessageBus>();
        var told = await OutboxTests.EventuallyAsync(() => Task.FromResult(bus.Published.Where(p => p.Type == MessageTypes.ExtrasPaid).ToList()), p => p.Count == 1, cancellationToken);
        Console.WriteLine($"MY HOME before={before} change={(int)change.StatusCode} again={(int)again.StatusCode} sessions={home.Stripe.SessionsCreated} after={after.GetProperty("state").GetString()} paidAt={after.GetProperty("paidAt")} | {told[0].Payload}");
        await Assert.That(before).IsEqualTo("Confirming");
        await Assert.That(change.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(home.Stripe.SessionsCreated).IsEqualTo(1);
        await Assert.That(after.GetProperty("state").GetString()).IsEqualTo("Paid");
    }

    [Test]
    public async Task Expired_checkout_page_reopens_the_basket(CancellationToken cancellationToken)
    {
        using var home = await HomeWithRoofAsync(cancellationToken);
        var (basketId, session) = await CheckoutWithAsync(home, cancellationToken, OakFlooring);
        await WebhookAsync(home, "evt_expired", "checkout.session.expired", session, basketId, 310_000, cancellationToken);
        var basket = await BasketAsync(home, cancellationToken);
        using var again = await CheckoutAsync(home, cancellationToken);
        Console.WriteLine($"EXPIRED basket={basket.GetProperty("state").GetString()} notice=\"{basket.GetProperty("notice").GetString()}\" checkoutAgain={(int)again.StatusCode} sessions={home.Stripe.SessionsCreated}");
        await Assert.That(basket.GetProperty("state").GetString()).IsEqualTo("Open");
        await Assert.That(again.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(home.Stripe.SessionsCreated).IsEqualTo(2); // a new attempt, a new key, a new page
    }
}