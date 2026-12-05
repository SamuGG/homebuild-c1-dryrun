using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>C8 Lab 1: Checkout Sessions for deposits, checked at the form the adapter sends to Stripe.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class DepositSessionTests(PostgresFixture postgres)
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";

    /// <summary>The system clock moved forward: a 1-hour hold (C3's minimum) seen 40 minutes later.</summary>
    private sealed class LaterClock(TimeSpan ahead) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + ahead;
    }

    private static async Task<(ApiFactory Factory, StubStripe Stripe)> NewApiAsync(PostgresFixture postgres, string? holdPeriod = null, TimeSpan? clockAhead = null)
    {
        var stripe = new StubStripe();
        var factory = await postgres.NewApiAsync(b =>
        {
            stripe.Install(b);
            if (clockAhead is { } ahead)
            {
                b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(new LaterClock(ahead)));
            }

            if (holdPeriod is not null)
            {
                b.UseSetting("Reservation:HoldPeriod", holdPeriod);
            }
        });
        return (factory, stripe);
    }

    private static HttpClient Buyer(ApiFactory factory, string sub = TestTokens.BuyerA)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", sub));
        return client;
    }

    private static async Task<(Guid Id, DateTimeOffset ExpiresAt)> ReserveAsync(HttpClient buyer, decimal deposit, CancellationToken cancellationToken)
    {
        using var response = await buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit, currency = "GBP" }, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Created);
        var body = JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return (body.GetProperty("id").GetGuid(), body.GetProperty("expiresAt").GetDateTimeOffset());
    }

    [Test]
    public async Task Session_created_only_for_held_reservation_owned_by_caller(CancellationToken cancellationToken)
    {
        var (factory, stripe) = await NewApiAsync(postgres);
        using var _ = factory;
        using var owner = Buyer(factory);
        using var other = Buyer(factory, TestTokens.OtherBuyer);
        var (id, _) = await ReserveAsync(owner, 1_000m, cancellationToken);

        using var byOther = await other.PostAsync($"/v2/reservations/{id}/deposit-session", null, cancellationToken);
        using var byOwner = await owner.PostAsync($"/v2/reservations/{id}/deposit-session", null, cancellationToken);
        using var cancelled = await owner.DeleteAsync($"/v2/reservations/{id}", cancellationToken);
        using var afterCancel = await owner.PostAsync($"/v2/reservations/{id}/deposit-session", null, cancellationToken);

        await Assert.That(byOther.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(byOwner.StatusCode).IsEqualTo(HttpStatusCode.Created);
        await Assert.That(cancelled.IsSuccessStatusCode).IsTrue();
        await Assert.That(afterCancel.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(stripe.Requests.Count).IsEqualTo(1);
        var (path, form, _) = stripe.Requests.Single();
        await Assert.That(path).IsEqualTo("/v1/checkout/sessions");
        await Assert.That(form["client_reference_id"]).IsEqualTo(id.ToString());
        await Assert.That(form["metadata[tenant_id]"]).IsEqualTo(HomeBuild.Api.Tenancy.Tenants.Demo.ToString());
        await Assert.That(form["metadata[unit_id]"]).IsEqualTo(Plot2);
        await Assert.That(form["success_url"]).IsEqualTo($"https://web.homebuild.test/my-home/deposit/{id}/paid");
    }

    [Test]
    public async Task Session_amount_matches_deposit_in_minor_units(CancellationToken cancellationToken)
    {
        var (factory, stripe) = await NewApiAsync(postgres);
        using var _ = factory;
        using var buyer = Buyer(factory);
        var (id, _) = await ReserveAsync(buyer, 1_234.56m, cancellationToken);

        using var response = await buyer.PostAsync($"/v2/reservations/{id}/deposit-session", null, cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Created);
        var form = stripe.Requests.Single().Form;
        await Assert.That(form["line_items[0][price_data][unit_amount]"]).IsEqualTo("123456");
        await Assert.That(form["line_items[0][price_data][currency]"]).IsEqualTo("gbp");
        await Assert.That(form["line_items[0][quantity]"]).IsEqualTo("1");
    }

    [Test]
    [Arguments("02:00:00", false)]
    [Arguments("7.00:00:00", true)]
    public async Task Session_expires_with_reservation(string holdPeriod, bool capped, CancellationToken cancellationToken)
    {
        var (factory, stripe) = await NewApiAsync(postgres, holdPeriod);
        using var _ = factory;
        using var buyer = Buyer(factory);
        var (id, holdEnds) = await ReserveAsync(buyer, 1_000m, cancellationToken);
        var before = DateTimeOffset.UtcNow;

        using var response = await buyer.PostAsync($"/v2/reservations/{id}/deposit-session", null, cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Created);
        var sent = DateTimeOffset.FromUnixTimeSeconds(long.Parse(stripe.Requests.Single().Form["expires_at"], System.Globalization.CultureInfo.InvariantCulture));
        var cap = before.UtcDateTime.AddHours(24);
        var expected = capped ? new DateTimeOffset(cap.Year, cap.Month, cap.Day, cap.Hour, 0, 0, TimeSpan.Zero) : holdEnds; // Lab 3: hourly grid
        await Assert.That(Math.Abs((sent - expected).TotalSeconds)).IsLessThan(5);
    }

    [Test]
    public async Task Session_refused_when_hold_ends_within_30_minutes(CancellationToken cancellationToken)
    {
        var (factory, stripe) = await NewApiAsync(postgres, "01:00:00", clockAhead: TimeSpan.FromMinutes(40));
        using var _ = factory;
        using var buyer = Buyer(factory);
        var (id, _) = await ReserveAsync(buyer, 1_000m, cancellationToken);

        using var response = await buyer.PostAsync($"/v2/reservations/{id}/deposit-session", null, cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(stripe.Requests.IsEmpty).IsTrue();
    }

    [Test]
    public async Task Retried_stripe_call_creates_one_session(CancellationToken cancellationToken)
    {
        // The client lost the first answer and retried with a new Idempotency-Key: HomeBuild's own key can't help, Stripe's must.
        var (factory, stripe) = await NewApiAsync(postgres);
        using var _ = factory;
        using var buyer = Buyer(factory);
        var (id, _) = await ReserveAsync(buyer, 1_000m, cancellationToken);

        using var first = await buyer.PostAsync($"/v2/reservations/{id}/deposit-session", null, cancellationToken);
        using var retry = await buyer.PostAsync($"/v2/reservations/{id}/deposit-session", null, cancellationToken);

        var a = JsonElement.Parse(await first.Content.ReadAsStringAsync(cancellationToken)).GetProperty("sessionId").GetString();
        var b = JsonElement.Parse(await retry.Content.ReadAsStringAsync(cancellationToken)).GetProperty("sessionId").GetString();
        var keys = stripe.Requests.Select(r => r.IdempotencyKey).ToList();
        await Assert.That(stripe.Requests.Count).IsEqualTo(2);
        await Assert.That(keys.Distinct().Count()).IsEqualTo(1);
        await Assert.That(keys[0]).StartsWith($"deposit-session:{id}:");
        await Assert.That(stripe.SessionsCreated).IsEqualTo(1);
        await Assert.That(b).IsEqualTo(a);
    }
}
