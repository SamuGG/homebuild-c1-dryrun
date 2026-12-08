using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C8 Lab 2: the Stripe webhook, with payloads the test signs itself.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class WebhookTests(PostgresFixture postgres)
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";
    private static readonly Guid Tenant = HomeBuild.Api.Tenancy.Tenants.Demo;

    // ConfigureAppConfiguration, not UseSetting: the factory's in-memory Payments:* (cleared) would win over a host setting.
    private Task<ApiFactory> NewApiAsync() => postgres.NewApiAsync(b => b.ConfigureAppConfiguration(c =>
        c.AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:WebhookSecret"] = StripeWebhooks.Secret })));

    /// <summary>Stripe calls with no token and no tenant header.</summary>
    private static HttpClient Stripe(ApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;
        client.DefaultRequestHeaders.Remove("X-Tenant-Id");
        return client;
    }

    private static async Task<Guid> ReserveAsync(ApiFactory factory, CancellationToken cancellationToken)
    {
        using var buyer = factory.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer"));
        using var response = await buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();
    }

    private static async Task<HttpStatusCode> DeliverAsync(HttpClient stripe, string payload, CancellationToken cancellationToken, string? signature = "sign")
    {
        using var request = StripeWebhooks.Request(payload, signature == "sign" ? StripeWebhooks.Sign(payload) : signature);
        using var response = await stripe.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }

    private static async Task<object?> ScalarAsync(ApiFactory api, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static Task<object?> StateAsync(ApiFactory api, Guid reservation, CancellationToken cancellationToken) =>
        ScalarAsync(api, $"SELECT split_part(state, '|', 1) FROM sales.reservations WHERE id = '{reservation}'", cancellationToken);

    [Test]
    public async Task Invalid_signature_returns_400(CancellationToken cancellationToken)
    {
        using var api = await NewApiAsync();
        using var stripe = Stripe(api);
        var payload = StripeWebhooks.SessionEvent("evt_bad", "checkout.session.completed", "cs_test_bad", Guid.NewGuid(), Tenant);

        var wrongSecret = await DeliverAsync(stripe, payload, cancellationToken, StripeWebhooks.Sign(payload, "whsec_someone_else"));
        var tampered = await DeliverAsync(stripe, payload.Replace("100000", "1", StringComparison.Ordinal), cancellationToken, StripeWebhooks.Sign(payload));
        var missing = await DeliverAsync(stripe, payload, cancellationToken, signature: null);

        await Assert.That(wrongSecret).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(tampered).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(missing).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That(await ScalarAsync(api, "SELECT count(*) FROM payments.processed_webhook_events", cancellationToken)).IsEqualTo(0L);
    }

    [Test]
    public async Task Webhook_is_anonymous_but_signature_protected(CancellationToken cancellationToken)
    {
        using var api = await NewApiAsync();
        using var stripe = Stripe(api);
        var reservation = await ReserveAsync(api, cancellationToken);
        var payload = StripeWebhooks.SessionEvent("evt_anon", "checkout.session.completed", "cs_test_anon", reservation, Tenant);
        var foreign = StripeWebhooks.SessionEvent("evt_foreign", "checkout.session.completed", "cs_test_foreign", null, null);

        var unsigned = await DeliverAsync(stripe, payload, cancellationToken, signature: null);
        var signedForeign = await DeliverAsync(stripe, foreign, cancellationToken);
        var signed = await DeliverAsync(stripe, payload, cancellationToken);

        await Assert.That(unsigned).IsEqualTo(HttpStatusCode.BadRequest); // not 401: no token is expected, the signature is the guard
        await Assert.That(signedForeign).IsEqualTo(HttpStatusCode.OK);    // not HomeBuild's: acknowledged and ignored
        await Assert.That(signed).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(await StateAsync(api, reservation, cancellationToken)).IsEqualTo("Confirmed");
        await Assert.That(await ScalarAsync(api, "SELECT count(*) FROM payments.deposits", cancellationToken)).IsEqualTo(1L);
    }

    [Test]
    public async Task Duplicate_event_is_processed_once(CancellationToken cancellationToken)
    {
        using var api = await NewApiAsync();
        using var stripe = Stripe(api);
        var reservation = await ReserveAsync(api, cancellationToken);
        var payload = StripeWebhooks.SessionEvent("evt_dup", "checkout.session.completed", "cs_test_dup", reservation, Tenant);

        var first = await DeliverAsync(stripe, payload, cancellationToken);
        var second = await DeliverAsync(stripe, payload, cancellationToken);

        await Assert.That(first).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(second).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(await ScalarAsync(api, "SELECT count(*) FROM payments.deposits", cancellationToken)).IsEqualTo(1L);
        await Assert.That(await ScalarAsync(api, "SELECT count(*) FROM payments.processed_webhook_events", cancellationToken)).IsEqualTo(1L);
        await Assert.That(await StateAsync(api, reservation, cancellationToken)).IsEqualTo("Confirmed");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Session_expired_then_completed_ends_confirmed(bool expiredFirst, CancellationToken cancellationToken)
    {
        using var api = await NewApiAsync();
        using var stripe = Stripe(api);
        var reservation = await ReserveAsync(api, cancellationToken);
        var expired = StripeWebhooks.SessionEvent("evt_exp", "checkout.session.expired", "cs_test_abandoned", reservation, Tenant);
        var completed = StripeWebhooks.SessionEvent("evt_done", "checkout.session.completed", "cs_test_paid", reservation, Tenant);

        foreach (var payload in expiredFirst ? new[] { expired, completed } : [completed, expired])
        {
            await Assert.That(await DeliverAsync(stripe, payload, cancellationToken)).IsEqualTo(HttpStatusCode.OK);
        }

        await Assert.That(await StateAsync(api, reservation, cancellationToken)).IsEqualTo("Confirmed");
        await Assert.That(await ScalarAsync(api, "SELECT string_agg(session_id || '=' || status, ',' ORDER BY session_id) FROM payments.deposits", cancellationToken))
            .IsEqualTo("cs_test_abandoned=Expired,cs_test_paid=Paid");
    }
}