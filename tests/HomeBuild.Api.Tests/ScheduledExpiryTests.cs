using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C9 Lab 5: a reservation's expiry arrives as a message from its one-time schedule (in memory here: <see cref="InMemoryReservationSchedules"/>
/// delivers to the in-memory <c>homebuild-scheduled</c> queue, as EventBridge Scheduler would). The handler's clock is a
/// <see cref="FakeTimeProvider"/>, moved past the hold's end only after the last HTTP call.
/// </summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class ScheduledExpiryTests(PostgresFixture postgres)
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";

    private sealed record Host(ApiFactory Api, FakeTimeProvider Clock, InMemoryReservationSchedules Schedules, InMemoryMessageBus Bus) : IDisposable
    {
        public void Dispose() => Api.Dispose();
    }

    private async Task<Host> NewHostAsync()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var api = await postgres.NewApiAsync(b =>
        {
            b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:WebhookSecret"] = StripeWebhooks.Secret }));
            b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock));
        });
        return new Host(api, clock, api.Services.GetRequiredService<InMemoryReservationSchedules>(), api.Services.GetRequiredService<InMemoryMessageBus>());
    }

    private static async Task<ReservationId> ReserveAsync(ApiFactory api, CancellationToken cancellationToken)
    {
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.BuyerA));
        buyer.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Created);
        return new ReservationId(JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid());
    }

    private static async Task PayAsync(ApiFactory api, ReservationId reservation, CancellationToken cancellationToken)
    {
        using var stripe = api.CreateClient();
        stripe.DefaultRequestHeaders.Authorization = null;
        var session = $"cs_test_{Guid.NewGuid():N}";
        var payload = StripeWebhooks.SessionEvent($"evt_{Guid.NewGuid():N}", "checkout.session.completed", session, reservation.Value, Tenants.Demo);
        using var request = StripeWebhooks.Request(payload, StripeWebhooks.Sign(payload));
        using var response = await stripe.SendAsync(request, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    private static async Task<string> SqlAsync(ApiFactory api, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync(cancellationToken))?.ToString() ?? "";
    }

    private static Task<string> StateAsync(ApiFactory api, ReservationId id, CancellationToken cancellationToken) =>
        SqlAsync(api, $"SELECT split_part(state, '|', 1) FROM sales.reservations WHERE id = '{id.Value}'", cancellationToken);

    private static Task<string> ExpiredEventsAsync(ApiFactory api, ReservationId id, CancellationToken cancellationToken) =>
        SqlAsync(api, $"SELECT count(*) FROM sales.outbox_messages WHERE type = 'ReservationExpired' AND payload->>'reservationId' = '{id.Value}'", cancellationToken);

    /// <summary>The consumer deletes a message only after its handler returned: wait for that, not for a fixed time.</summary>
    private static async Task WaitForDeletesAsync(InMemoryMessageBus bus, int count, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (bus.Deleted < count)
        {
            await Task.Delay(50, timeout.Token);
        }
    }

    [Test]
    public async Task Expiry_message_expires_held_reservation(CancellationToken cancellationToken)
    {
        using var host = await NewHostAsync();
        var reservation = await ReserveAsync(host.Api, cancellationToken);
        await Assert.That(host.Schedules.At(reservation)).IsNotNull();

        host.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        var before = host.Bus.Deleted;
        host.Schedules.Fire(reservation);
        await WaitForDeletesAsync(host.Bus, before + 1, cancellationToken);

        await Assert.That(await StateAsync(host.Api, reservation, cancellationToken)).IsEqualTo("Expired");
        await Assert.That(await SqlAsync(host.Api, $"SELECT status FROM sales.units WHERE id = '{Plot2}'", cancellationToken)).IsEqualTo("Available");
        await Assert.That(await ExpiredEventsAsync(host.Api, reservation, cancellationToken)).IsEqualTo("1");
    }

    [Test]
    public async Task Expiry_after_payment_does_nothing(CancellationToken cancellationToken)
    {
        // The Break, as a test: the deposit is paid but the schedule's deletion fails, so it fires anyway.
        using var host = await NewHostAsync();
        var reservation = await ReserveAsync(host.Api, cancellationToken);
        host.Schedules.FailDeletes = true;
        await PayAsync(host.Api, reservation, cancellationToken);
        await Assert.That(host.Schedules.Exists(reservation)).IsTrue();

        host.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        var before = host.Bus.Deleted;
        host.Schedules.Fire(reservation);
        await WaitForDeletesAsync(host.Bus, before + 1, cancellationToken);

        await Assert.That(await StateAsync(host.Api, reservation, cancellationToken)).IsEqualTo("Confirmed");
        await Assert.That(await ExpiredEventsAsync(host.Api, reservation, cancellationToken)).IsEqualTo("0");
    }

    [Test]
    public async Task Paying_deletes_the_schedule(CancellationToken cancellationToken)
    {
        using var host = await NewHostAsync();
        var reservation = await ReserveAsync(host.Api, cancellationToken);
        await Assert.That(host.Schedules.Exists(reservation)).IsTrue();

        await PayAsync(host.Api, reservation, cancellationToken);

        await Assert.That(host.Schedules.Exists(reservation)).IsFalse();
        await Assert.That(await StateAsync(host.Api, reservation, cancellationToken)).IsEqualTo("Confirmed");
    }

    [Test]
    public async Task Duplicate_expiry_message_changes_nothing(CancellationToken cancellationToken)
    {
        using var host = await NewHostAsync();
        var reservation = await ReserveAsync(host.Api, cancellationToken);
        host.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));

        // EventBridge Scheduler delivers at least once: the same message twice.
        var body = JsonSerializer.Serialize(new ScheduledMessage(MessageTypes.ReservationExpiryDue, Tenants.Demo, reservation.Value), MessageJson.Options);
        var before = host.Bus.Deleted;
        host.Bus.Send(InMemoryReservationSchedules.Queue, body);
        host.Bus.Send(InMemoryReservationSchedules.Queue, body);
        await WaitForDeletesAsync(host.Bus, before + 2, cancellationToken);

        await Assert.That(await StateAsync(host.Api, reservation, cancellationToken)).IsEqualTo("Expired");
        await Assert.That(await ExpiredEventsAsync(host.Api, reservation, cancellationToken)).IsEqualTo("1");
    }

    [Test]
    public async Task Expiry_before_hold_end_does_nothing(CancellationToken cancellationToken)
    {
        // A schedule that fires early (or a hold moved later) leaves the reservation held.
        using var host = await NewHostAsync();
        var reservation = await ReserveAsync(host.Api, cancellationToken);
        var before = host.Bus.Deleted;
        host.Schedules.Fire(reservation);
        await WaitForDeletesAsync(host.Bus, before + 1, cancellationToken);

        await Assert.That(await StateAsync(host.Api, reservation, cancellationToken)).IsEqualTo("Held");
    }
}