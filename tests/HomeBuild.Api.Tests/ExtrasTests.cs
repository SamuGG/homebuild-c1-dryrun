using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using HomeBuild.Api.Modules.Extras;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain.Construction;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C10 Lab 1: extras open and close with milestones, from MilestoneCompleted on Extras' own queue.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class ExtrasTests(PostgresFixture postgres)
{
    public const string Development = "0199a4f0-0000-7000-8000-000000000001";
    private const string Plot1 = "0199a4f0-0000-7000-8001-000000000001";
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";
    private const string KitchenPremium = "Kitchen upgrade: premium"; // seeded: unlocked by Frame, closed by FirstFix

    internal static ReceivedMessage Completed(string unit, Milestone milestone, long version, Guid? messageId = null, bool withDevelopment = true) =>
        new("r", messageId ?? Guid.CreateVersion7(), MessageTypes.MilestoneCompleted,
            JsonSerializer.Serialize(new MilestoneCompletedMessage(Tenants.Demo, Guid.Parse(unit), milestone.ToString(), DateTimeOffset.UtcNow, version,
                withDevelopment ? Guid.Parse(Development) : null), MessageJson.Options), 1);

    /// <summary>The extras open for a unit now, as the buyer's endpoint computes them (rule over the read model).</summary>
    private static async Task<List<string>> OpenAsync(ApiFactory api, string unit, CancellationToken cancellationToken)
    {
        await using var scope = api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = Tenants.Demo;
        var db = scope.ServiceProvider.GetRequiredService<ExtrasDbContext>();
        var progress = db.UnitProgress.SingleOrDefault(p => p.UnitId == Guid.Parse(unit));
        return [.. db.Extras.Where(e => e.DevelopmentId == Guid.Parse(Development)).AsEnumerable()
            .Where(e => ExtrasRules.IsOpen(e, progress?.LatestMilestone)).Select(e => e.Name).Order(StringComparer.Ordinal)];
    }

    internal static async Task<string> LatestMilestoneAsync(string connectionString, string unit, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand($"SELECT latest_milestone FROM extras.unit_progress WHERE unit_id = '{unit}'", connection);
        return (await command.ExecuteScalarAsync(cancellationToken))?.ToString() ?? "";
    }

    private static int Unlocked(ApiFactory api) =>
        api.Services.GetRequiredService<InMemoryMessageBus>().Published.Count(p => p.Type == MessageTypes.ExtrasUnlocked);

    [Test]
    public async Task Extras_open_when_unlock_milestone_completes(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync(OutboxTests.RelayOn);
        var consumer = api.Services.GetRequiredService<ExtrasConsumer>();

        await Assert.That(await consumer.ProcessAsync(Completed(Plot1, Milestone.Foundations, 1), cancellationToken)).IsEqualTo(ExtrasOutcome.Unlocked); // parking
        await Assert.That(await OpenAsync(api, Plot1, cancellationToken)).DoesNotContain(KitchenPremium);
        await Assert.That(await consumer.ProcessAsync(Completed(Plot1, Milestone.Frame, 2), cancellationToken)).IsEqualTo(ExtrasOutcome.Unlocked);

        var open = await OpenAsync(api, Plot1, cancellationToken);
        Console.WriteLine($"OPEN after Frame: {string.Join(", ", open)}");
        await Assert.That(open).Contains(KitchenPremium);
        // Only the extras that just opened go out, and they reach the notifications queue through Extras' outbox.
        var bus = api.Services.GetRequiredService<InMemoryMessageBus>();
        var unlocked = await OutboxTests.EventuallyAsync(() => Task.FromResult(bus.Published.Where(p => p.Type == MessageTypes.ExtrasUnlocked).ToList()), p => p.Count == 2, cancellationToken);
        var frame = JsonSerializer.Deserialize<ExtrasUnlockedMessage>(unlocked[1].Payload, MessageJson.Options)!;
        Console.WriteLine($"UNLOCKED {unlocked[1].Payload}");
        await Assert.That(frame.Extras).IsEquivalentTo(["Kitchen upgrade: designer", KitchenPremium, "Oak flooring"]);
        await Assert.That(frame.UnitId).IsEqualTo(Guid.Parse(Plot1));
    }

    /// <summary>
    /// Found on the real queue (C10 Lab 1 quick win): Foundations and Frame completed a second apart reached the consumer together,
    /// both inserted the unit's first progress row, and the loser's 23505 was taken for a duplicate, so Frame was lost.
    /// A conflict that isn't the inbox key must throw, so SQS redelivers; the redelivery then applies.
    /// </summary>
    [Test]
    public async Task Concurrent_first_events_for_a_unit_are_all_applied(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        var consumer = api.Services.GetRequiredService<ExtrasConsumer>();
        string[] units = [Plot1, Plot2, "0199a4f0-0000-7000-8001-000000000003", "0199a4f0-0000-7000-8001-000000000005", "0199a4f0-0000-7000-8001-000000000006"];
        var deliveries = units.SelectMany(u => new[] { Completed(u, Milestone.Foundations, 1), Completed(u, Milestone.Frame, 2) }).ToList();

        async Task<ExtrasOutcome> DeliverAsync(ReceivedMessage message)
        {
            try
            {
                return await consumer.ProcessAsync(message, cancellationToken);
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException)
            {
                return await consumer.ProcessAsync(message, cancellationToken); // what SQS does after the visibility timeout
            }
        }

        var outcomes = await Task.WhenAll(deliveries.Select(DeliverAsync));
        Console.WriteLine($"CONCURRENT {string.Join(", ", outcomes)}");
        await Assert.That(outcomes).DoesNotContain(ExtrasOutcome.Duplicate);
        foreach (var unit in units)
        {
            await Assert.That(await LatestMilestoneAsync(api.ConnectionString, unit, cancellationToken)).IsEqualTo("Frame");
        }
    }

    [Test]
    public async Task Extras_close_when_close_milestone_completes(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        var consumer = api.Services.GetRequiredService<ExtrasConsumer>();
        await consumer.ProcessAsync(Completed(Plot1, Milestone.Frame, 2), cancellationToken);
        await Assert.That(await OpenAsync(api, Plot1, cancellationToken)).Contains(KitchenPremium);

        await consumer.ProcessAsync(Completed(Plot1, Milestone.Roof, 3), cancellationToken);
        await consumer.ProcessAsync(Completed(Plot1, Milestone.FirstFix, 4), cancellationToken);

        await Assert.That(await OpenAsync(api, Plot1, cancellationToken)).DoesNotContain(KitchenPremium);
    }

    [Test]
    public async Task Duplicate_milestone_event_does_not_reopen_closed_extras(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        var consumer = api.Services.GetRequiredService<ExtrasConsumer>();
        var frame = Completed(Plot1, Milestone.Frame, 2);
        await consumer.ProcessAsync(frame, cancellationToken);
        await consumer.ProcessAsync(Completed(Plot1, Milestone.FirstFix, 4), cancellationToken);

        // The same message again (SQS at-least-once), and the same event republished with a new message ID.
        var redelivered = await consumer.ProcessAsync(frame with { ReceiveCount = 2 }, cancellationToken);
        var republished = await consumer.ProcessAsync(Completed(Plot1, Milestone.Frame, 2), cancellationToken);

        Console.WriteLine($"DUPLICATE redelivered={redelivered} republished={republished} latest={await LatestMilestoneAsync(api.ConnectionString, Plot1, cancellationToken)}");
        await Assert.That(redelivered).IsEqualTo(ExtrasOutcome.Duplicate);
        await Assert.That(republished).IsEqualTo(ExtrasOutcome.Stale);
        await Assert.That(await OpenAsync(api, Plot1, cancellationToken)).DoesNotContain(KitchenPremium);
    }

    [Test]
    public async Task Older_milestone_event_is_ignored(CancellationToken cancellationToken)
    {
        // The Break, as a test: the close milestone arrives before the unlock milestone. The version keeps the extra closed.
        using var api = await postgres.NewApiAsync();
        var consumer = api.Services.GetRequiredService<ExtrasConsumer>();

        var closeFirst = await consumer.ProcessAsync(Completed(Plot1, Milestone.FirstFix, 4), cancellationToken);
        var unlockLate = await consumer.ProcessAsync(Completed(Plot1, Milestone.Frame, 2), cancellationToken);

        Console.WriteLine($"OLDER closeFirst={closeFirst} unlockLate={unlockLate} latest={await LatestMilestoneAsync(api.ConnectionString, Plot1, cancellationToken)} unlockedEvents={Unlocked(api)}");
        await Assert.That(unlockLate).IsEqualTo(ExtrasOutcome.Stale);
        await Assert.That(await LatestMilestoneAsync(api.ConnectionString, Plot1, cancellationToken)).IsEqualTo("FirstFix");
        await Assert.That(await OpenAsync(api, Plot1, cancellationToken)).DoesNotContain(KitchenPremium);
    }

    public static IEnumerable<Func<(Milestone Latest, bool Open)>> KitchenWindow() =>
        Enum.GetValues<Milestone>().Select(m => (Func<(Milestone, bool)>)(() => (m, m >= Milestone.Frame && m < Milestone.FirstFix)));

    [Test]
    [MethodDataSource(nameof(KitchenWindow))]
    public async Task Extra_is_never_open_before_unlock_or_after_close(Milestone latest, bool open)
    {
        // Every milestone: the kitchen upgrade (Frame → FirstFix) is open only from Frame until FirstFix completes.
        var kitchen = new ExtraDefinition { Name = KitchenPremium, UnlockMilestone = Milestone.Frame, CloseMilestone = Milestone.FirstFix };
        await Assert.That(ExtrasRules.IsOpen(kitchen, latest)).IsEqualTo(open);
        await Assert.That(ExtrasRules.IsOpen(kitchen, null)).IsFalse(); // no milestone seen since Extras arrived
    }

    [Test]
    public async Task Buyer_sees_extras_open_after_a_milestone_through_the_queue(CancellationToken cancellationToken)
    {
        // The quick win end to end in memory: buyer reserves, site manager completes the roof, the queue opens the extras.
        using var api = await postgres.NewApiAsync(OutboxTests.RelayOn);
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.BuyerA));
        using var siteManager = api.CreateClient();
        siteManager.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("site-manager", TestTokens.SiteManagerA));
        using var reserved = await buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        var reservation = JsonElement.Parse(await reserved.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();

        using var completed = await siteManager.PostAsJsonAsync($"/v2/units/{Plot2}/milestones/Roof/complete", new { }, cancellationToken);
        await Assert.That(completed.StatusCode).IsEqualTo(HttpStatusCode.OK);

        var open = await OutboxTests.EventuallyAsync(
            async () => await buyer.GetFromJsonAsync<List<JsonElement>>($"/v2/reservations/{reservation}/extras", cancellationToken) ?? [],
            o => o.Any(e => e.GetProperty("name").GetString() == "Smart home pack"), cancellationToken);
        Console.WriteLine($"BUYER {string.Join(", ", open.Select(e => e.GetProperty("name").GetString()))}");
        await Assert.That(open.Select(e => e.GetProperty("name").GetString())).Contains("Solar panels");

        // Another buyer can't see this home's extras (C4's BOLA): not found.
        using var other = api.CreateClient();
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.OtherBuyer));
        using var theirs = await other.GetAsync($"/v2/reservations/{reservation}/extras", cancellationToken);
        await Assert.That(theirs.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        // Staff see every extra and its window.
        var all = await siteManager.GetFromJsonAsync<List<JsonElement>>($"/v2/developments/{Development}/extras", cancellationToken);
        await Assert.That(all!.Count).IsEqualTo(7);
    }
}