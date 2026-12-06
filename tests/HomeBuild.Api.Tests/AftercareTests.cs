using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain.Aftercare;
using HomeBuild.Testing;
using HomeBuild.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C10 Lab 3: handover, and the snag lifecycle driven from its transition table over the API.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class AftercareTests(PostgresFixture postgres)
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";
    private const string Development = ExtrasTests.Development;

    private sealed record Home(ApiFactory Api, HttpClient Buyer, HttpClient SiteManager, HttpClient OtherSiteManager, Guid Reservation) : IDisposable
    {
        public HttpClient As(SnagActor actor) => actor == SnagActor.Buyer ? Buyer : SiteManager;

        public void Dispose()
        {
            Buyer.Dispose();
            SiteManager.Dispose();
            OtherSiteManager.Dispose();
            Api.Dispose();
        }
    }

    private static HttpClient Client(ApiFactory api, string role, string sub)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access(role, sub));
        return client;
    }

    /// <summary>Buyer A reserves Plot 2 and pays the deposit (C8's webhook): a confirmed reservation, not yet handed over.</summary>
    private async Task<Home> ConfirmedAsync(CancellationToken cancellationToken, Action<IWebHostBuilder>? configure = null)
    {
        var stripe = new StubStripe();
        var api = await postgres.NewApiAsync(b =>
        {
            stripe.Install(b);
            configure?.Invoke(b);
            b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:WebhookSecret"] = StripeWebhooks.Secret }));
        });
        var home = new Home(api, Client(api, "buyer", TestTokens.BuyerA), Client(api, "site-manager", TestTokens.SiteManagerA),
            Client(api, "site-manager", TestTokens.SiteManagerB), Guid.Empty);
        using var reserved = await home.Buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken);
        var reservation = JsonElement.Parse(await reserved.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();
        var payload = StripeWebhooks.SessionEvent($"evt_{reservation:N}", "checkout.session.completed", $"cs_{reservation:N}", reservation, Tenants.Demo);
        using var webhook = api.CreateClient();
        using var paid = await webhook.SendAsync(StripeWebhooks.Request(payload, StripeWebhooks.Sign(payload)), cancellationToken);
        await Assert.That(paid.StatusCode).IsEqualTo(HttpStatusCode.OK);
        return home with { Reservation = reservation };
    }

    private static readonly object CompleteChecklist = new { done = new[] { "Keys", "Meter readings", "Warranty documents" }, warranties = new[] { "NHBC Buildmark", "Boiler warranty" } };

    private static readonly object IncompleteChecklist = new { done = new[] { "Keys" }, warranties = new[] { "NHBC Buildmark" } };

    private async Task<Home> HandedOverAsync(CancellationToken cancellationToken, Action<IWebHostBuilder>? configure = null)
    {
        var home = await ConfirmedAsync(cancellationToken, configure);
        using var handover = await home.SiteManager.PostAsJsonAsync($"/v2/units/{Plot2}/handover", CompleteChecklist, cancellationToken);
        await Assert.That(handover.StatusCode).IsEqualTo(HttpStatusCode.Created);
        return home;
    }

    private static async Task<Guid> NewSnagAsync(Home home, CancellationToken cancellationToken, bool report = false)
    {
        using var created = await home.Buyer.PostAsJsonAsync($"/v2/reservations/{home.Reservation}/snags",
            new { area = "Kitchen", description = "Cupboard door won't close", severity = "Minor", report }, cancellationToken);
        await Assert.That(created.StatusCode).IsEqualTo(HttpStatusCode.Created);
        return JsonElement.Parse(await created.Content.ReadAsStringAsync(cancellationToken)).GetProperty("id").GetGuid();
    }

    private static async Task<HttpResponseMessage> ActAsync(Home home, Guid snag, SnagAction action, SnagActor actor, CancellationToken cancellationToken) =>
        await home.As(actor).PostAsJsonAsync($"/v2/snags/{snag}/{action.ToString().ToLowerInvariant()}",
            new { visitOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3) }, cancellationToken);

    private static async Task<string> StateAsync(Home home, Guid snag, CancellationToken cancellationToken) =>
        JsonElement.Parse(await home.SiteManager.GetStringAsync($"/v2/snags/{snag}", cancellationToken)).GetProperty("state").GetString()!;

    /// <summary>How to reach each state from Draft, through the brief's transitions.</summary>
    private static readonly Dictionary<string, (SnagAction, SnagActor)[]> PathTo = new()
    {
        ["Draft"] = [],
        ["Reported"] = [(SnagAction.Report, SnagActor.Buyer)],
        ["Acknowledged"] = [(SnagAction.Report, SnagActor.Buyer), (SnagAction.Acknowledge, SnagActor.SiteManager)],
        ["Scheduled"] = [(SnagAction.Report, SnagActor.Buyer), (SnagAction.Acknowledge, SnagActor.SiteManager), (SnagAction.Schedule, SnagActor.SiteManager)],
        ["Fixed"] = [(SnagAction.Report, SnagActor.Buyer), (SnagAction.Acknowledge, SnagActor.SiteManager), (SnagAction.Schedule, SnagActor.SiteManager), (SnagAction.Fix, SnagActor.SiteManager)],
        ["SnagConfirmed"] = [(SnagAction.Report, SnagActor.Buyer), (SnagAction.Acknowledge, SnagActor.SiteManager), (SnagAction.Schedule, SnagActor.SiteManager), (SnagAction.Fix, SnagActor.SiteManager), (SnagAction.Confirm, SnagActor.Buyer)],
        ["Closed"] = [(SnagAction.Report, SnagActor.Buyer), (SnagAction.Acknowledge, SnagActor.SiteManager), (SnagAction.Schedule, SnagActor.SiteManager), (SnagAction.Fix, SnagActor.SiteManager), (SnagAction.Confirm, SnagActor.Buyer), (SnagAction.Close, SnagActor.SiteManager)],
        ["Disputed"] = [(SnagAction.Report, SnagActor.Buyer), (SnagAction.Acknowledge, SnagActor.SiteManager), (SnagAction.Schedule, SnagActor.SiteManager), (SnagAction.Fix, SnagActor.SiteManager), (SnagAction.Dispute, SnagActor.Buyer)],
    };

    private static async Task<Guid> SnagInAsync(Home home, string state, CancellationToken cancellationToken)
    {
        var snag = await NewSnagAsync(home, cancellationToken);
        foreach (var (action, actor) in PathTo[state])
        {
            using var moved = await ActAsync(home, snag, action, actor, cancellationToken);
            await Assert.That(moved.StatusCode).IsEqualTo(HttpStatusCode.OK);
        }

        return snag;
    }

    public static IEnumerable<Func<(string From, SnagAction Action, SnagActor Actor, string To)>> Allowed() =>
        SnagSpec.Transitions.Select(kv => (Func<(string, SnagAction, SnagActor, string)>)(() => (kv.Key.State, kv.Key.Action, kv.Key.Actor, kv.Value)));

    public static IEnumerable<Func<string>> States() => SnagState.All.Select(s => (Func<string>)(() => s.Name));

    [Test]
    [MethodDataSource(nameof(Allowed))]
    public async Task Every_allowed_transition_and_actor(string from, SnagAction action, SnagActor actor, string to, CancellationToken cancellationToken)
    {
        using var home = await HandedOverAsync(cancellationToken);
        var snag = await SnagInAsync(home, from, cancellationToken);
        using var response = await ActAsync(home, snag, action, actor, cancellationToken);
        var state = await StateAsync(home, snag, cancellationToken);
        Console.WriteLine($"ALLOWED {from} --{action}/{actor}--> {(int)response.StatusCode} {state}");
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(state).IsEqualTo(to);
    }

    [Test]
    [MethodDataSource(nameof(States))]
    public async Task Every_refused_action_and_actor_from_each_state(string state, CancellationToken cancellationToken)
    {
        // One snag in the state; every (action, actor) the brief doesn't allow from it must be refused and change nothing.
        using var home = await HandedOverAsync(cancellationToken);
        var snag = await SnagInAsync(home, state, cancellationToken);
        var results = new List<string>();
        foreach (var action in Enum.GetValues<SnagAction>())
        {
            foreach (var actor in Enum.GetValues<SnagActor>())
            {
                if (SnagSpec.Transitions.ContainsKey((state, action, actor)))
                {
                    continue;
                }

                using var response = await ActAsync(home, snag, action, actor, cancellationToken);
                var otherParty = SnagSpec.AllowedFrom(state, action);
                results.Add($"{action}/{actor}={(int)response.StatusCode}");
                await Assert.That(response.StatusCode).IsEqualTo(otherParty ? HttpStatusCode.Forbidden : HttpStatusCode.Conflict);
            }
        }

        Console.WriteLine($"REFUSED from {state}: {string.Join(" ", results)}");
        await Assert.That(await StateAsync(home, snag, cancellationToken)).IsEqualTo(state);
    }

    [Test]
    public async Task Buyer_cannot_schedule(CancellationToken cancellationToken)
    {
        using var home = await HandedOverAsync(cancellationToken);
        var snag = await SnagInAsync(home, "Acknowledged", cancellationToken);
        using var response = await ActAsync(home, snag, SnagAction.Schedule, SnagActor.Buyer, cancellationToken);
        var problem = JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).GetProperty("detail").GetString();
        Console.WriteLine($"BUYER SCHEDULE {(int)response.StatusCode} \"{problem}\" state={await StateAsync(home, snag, cancellationToken)}");
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await Assert.That(await StateAsync(home, snag, cancellationToken)).IsEqualTo("Acknowledged");
    }

    [Test]
    public async Task Site_manager_of_another_development_cannot_act(CancellationToken cancellationToken)
    {
        using var home = await HandedOverAsync(cancellationToken);
        var snag = await SnagInAsync(home, "Reported", cancellationToken);
        using var act = await home.OtherSiteManager.PostAsJsonAsync($"/v2/snags/{snag}/acknowledge", new { }, cancellationToken);
        using var read = await home.OtherSiteManager.GetAsync($"/v2/snags/{snag}", cancellationToken);
        using var note = await home.OtherSiteManager.PostAsJsonAsync($"/v2/snags/{snag}/comments", new { text = "mine now", @internal = true }, cancellationToken);
        using var list = await home.OtherSiteManager.GetAsync($"/v2/developments/{Development}/snags", cancellationToken);
        using var handover = await home.OtherSiteManager.PostAsJsonAsync($"/v2/units/{Plot2}/handover", CompleteChecklist, cancellationToken);
        Console.WriteLine($"OTHER SITE act={(int)act.StatusCode} read={(int)read.StatusCode} note={(int)note.StatusCode} list={(int)list.StatusCode} handover={(int)handover.StatusCode} state={await StateAsync(home, snag, cancellationToken)}");
        await Assert.That(new[] { act.StatusCode, read.StatusCode, note.StatusCode, list.StatusCode, handover.StatusCode }).All(s => s == HttpStatusCode.NotFound);
        await Assert.That(await StateAsync(home, snag, cancellationToken)).IsEqualTo("Reported");
    }

    [Test]
    public async Task Disputed_returns_to_scheduled(CancellationToken cancellationToken)
    {
        using var home = await HandedOverAsync(cancellationToken);
        var snag = await SnagInAsync(home, "Fixed", cancellationToken);
        using var disputed = await ActAsync(home, snag, SnagAction.Dispute, SnagActor.Buyer, cancellationToken);
        using var rescheduled = await ActAsync(home, snag, SnagAction.Schedule, SnagActor.SiteManager, cancellationToken);
        var view = JsonElement.Parse(await home.Buyer.GetStringAsync($"/v2/snags/{snag}", cancellationToken));
        var timeline = view.GetProperty("timeline").EnumerateArray().Select(e => $"{e.GetProperty("from").GetString() ?? "-"}>{e.GetProperty("to").GetString()} by {e.GetProperty("actor").GetString()}").ToList();
        Console.WriteLine($"DISPUTED {(int)disputed.StatusCode},{(int)rescheduled.StatusCode} state={view.GetProperty("state").GetString()} timeline: {string.Join("; ", timeline)}");
        await Assert.That(view.GetProperty("state").GetString()).IsEqualTo("Scheduled");
        await Assert.That(timeline.TakeLast(2)).IsEquivalentTo(["Fixed>Disputed by buyer", "Disputed>Scheduled by site-manager"]);
    }

    [Test]
    public async Task Internal_notes_not_in_buyer_dto(CancellationToken cancellationToken)
    {
        using var home = await HandedOverAsync(cancellationToken);
        var snag = await SnagInAsync(home, "Reported", cancellationToken);
        using var note = await home.SiteManager.PostAsJsonAsync($"/v2/snags/{snag}/comments", new { text = "Subcontractor blamed: check invoice", @internal = true }, cancellationToken);
        using var comment = await home.SiteManager.PostAsJsonAsync($"/v2/snags/{snag}/comments", new { text = "We'll look at it next week", @internal = false }, cancellationToken);
        using var buyerNote = await home.Buyer.PostAsJsonAsync($"/v2/snags/{snag}/comments", new { text = "secret", @internal = true }, cancellationToken);

        var buyerOne = await home.Buyer.GetStringAsync($"/v2/snags/{snag}", cancellationToken);
        var buyerList = await home.Buyer.GetStringAsync($"/v2/reservations/{home.Reservation}/snags", cancellationToken);
        var staff = await home.SiteManager.GetStringAsync($"/v2/snags/{snag}", cancellationToken);
        Console.WriteLine($"NOTES note={(int)note.StatusCode} comment={(int)comment.StatusCode} buyerInternal={(int)buyerNote.StatusCode} buyerSees={buyerOne.Contains("Subcontractor", StringComparison.Ordinal)}/{buyerList.Contains("Subcontractor", StringComparison.Ordinal)} staffSees={staff.Contains("Subcontractor", StringComparison.Ordinal)} buyerSeesComment={buyerOne.Contains("next week", StringComparison.Ordinal)}");
        await Assert.That(buyerOne).DoesNotContain("Subcontractor");
        await Assert.That(buyerOne).DoesNotContain("InternalNote");
        await Assert.That(buyerList).DoesNotContain("Subcontractor");
        await Assert.That(buyerOne).Contains("next week");
        await Assert.That(staff).Contains("Subcontractor");
        await Assert.That(buyerNote.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task Handover_needs_a_confirmed_reservation_and_publishes_the_pack(CancellationToken cancellationToken)
    {
        using var home = await ConfirmedAsync(cancellationToken);
        using var incomplete = await home.SiteManager.PostAsJsonAsync($"/v2/units/{Plot2}/handover", IncompleteChecklist, cancellationToken);
        using var snagBefore = await home.Buyer.PostAsJsonAsync($"/v2/reservations/{home.Reservation}/snags", new { area = "Hall", description = "Scuff", severity = "Minor" }, cancellationToken);
        using var done = await home.SiteManager.PostAsJsonAsync($"/v2/units/{Plot2}/handover", CompleteChecklist, cancellationToken);
        using var again = await home.SiteManager.PostAsJsonAsync($"/v2/units/{Plot2}/handover", CompleteChecklist, cancellationToken);
        var pack = JsonElement.Parse(await home.Buyer.GetStringAsync($"/v2/reservations/{home.Reservation}/handover", cancellationToken));
        var ends = DateOnly.Parse(pack.GetProperty("defectsPeriodEndsOn").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        await using var connection = new NpgsqlConnection(home.Api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM aftercare.outbox_messages WHERE type = 'HandoverCompleted'", connection);
        var published = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        Console.WriteLine($"HANDOVER incomplete={(int)incomplete.StatusCode} snagBefore={(int)snagBefore.StatusCode} done={(int)done.StatusCode} again={(int)again.StatusCode} ends={ends:yyyy-MM-dd} warranties={pack.GetProperty("warranties")} outbox={published}");
        await Assert.That(incomplete.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
        await Assert.That(snagBefore.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(again.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(ends).IsEqualTo(DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(24));
        await Assert.That(published).IsEqualTo(1);
    }

    [Test]
    public async Task Handover_refused_for_a_held_reservation(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var buyer = Client(api, "buyer", TestTokens.BuyerA);
        using var siteManager = Client(api, "site-manager", TestTokens.SiteManagerA);
        using (await buyer.PostAsJsonAsync($"/v2/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken))
        {
        }

        using var response = await siteManager.PostAsJsonAsync($"/v2/units/{Plot2}/handover", CompleteChecklist, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
    }

    [Test]
    public async Task Reporting_a_snag_puts_SnagReported_in_the_outbox_and_on_the_site_list(CancellationToken cancellationToken)
    {
        using var home = await HandedOverAsync(cancellationToken);
        var snag = await NewSnagAsync(home, cancellationToken, report: true);
        var list = JsonElement.Parse(await home.SiteManager.GetStringAsync($"/v2/developments/{Development}/snags?state=Reported", cancellationToken));
        await using var connection = new NpgsqlConnection(home.Api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT payload::text FROM aftercare.outbox_messages WHERE type = 'SnagReported'", connection);
        var payload = (string?)await command.ExecuteScalarAsync(cancellationToken);
        Console.WriteLine($"REPORTED list={list.GetArrayLength()} first={list[0].GetProperty("state").GetString()} outbox={payload}");
        await Assert.That(list[0].GetProperty("id").GetGuid()).IsEqualTo(snag);
        await Assert.That(payload).Contains(snag.ToString());
    }

    // C10 Lab 4: snag photos.

    private sealed class FakeUrlSigner : IObjectUrlSigner
    {
        public List<string> Signed { get; } = [];

        public bool IsConfigured => true;

        public Task<Uri> PresignGetAsync(string key, TimeSpan expiry, CancellationToken cancellationToken)
        {
            Signed.Add(key);
            return Task.FromResult(new Uri($"https://photos.example.test/{key}?expires={expiry.TotalSeconds}"));
        }
    }

    private static string PhotoKey(Guid snag) => $"snags/{Tenants.Demo}/{snag}/{Guid.NewGuid()}.jpg";

    public static IEnumerable<Func<string>> BadPhotoKeys() =>
    [
        () => $"snags/{Tenants.Demo}/{Guid.NewGuid()}/{Guid.NewGuid()}.jpg",         // another snag
        () => $"snags/{Guid.NewGuid()}/{{snag}}/{Guid.NewGuid()}.jpg",               // another tenant
        () => $"documents/{Tenants.Demo}/{{snag}}/{Guid.NewGuid()}.jpg",             // another prefix
        () => $"snags/{Tenants.Demo}/{{snag}}/../../other/{Guid.NewGuid()}.jpg",     // climbing out
        () => $"snags/{Tenants.Demo}/{{snag}}/{Guid.NewGuid()}.exe",                 // not a photo
        () => $"snags/{Tenants.Demo}/{{snag}}/",                                     // the folder itself
    ];

    [Test]
    [MethodDataSource(nameof(BadPhotoKeys))]
    public async Task Photo_key_outside_the_snag_is_rejected(string template, CancellationToken cancellationToken)
    {
        using var home = await HandedOverAsync(cancellationToken);
        var snag = await NewSnagAsync(home, cancellationToken);
        var key = template.Replace("{snag}", snag.ToString(), StringComparison.Ordinal);
        using var response = await home.Buyer.PostAsJsonAsync($"/v2/snags/{snag}/photos", new { key }, cancellationToken);
        Console.WriteLine($"PHOTO KEY {key} -> {(int)response.StatusCode}");
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);

        using var good = await home.Buyer.PostAsJsonAsync($"/v2/snags/{snag}/photos", new { key = PhotoKey(snag) }, cancellationToken);
        await Assert.That(good.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async Task Other_buyer_cannot_get_a_photo_url(CancellationToken cancellationToken)
    {
        var signer = new FakeUrlSigner();
        using var home = await HandedOverAsync(cancellationToken,
            b => b.ConfigureTestServices(s => s.AddSingleton<IObjectUrlSigner>(signer)));
        var snag = await NewSnagAsync(home, cancellationToken);
        var key = PhotoKey(snag);
        using var added = await home.Buyer.PostAsJsonAsync($"/v2/snags/{snag}/photos", new { key }, cancellationToken);
        var body = await added.Content.ReadAsStringAsync(cancellationToken);
        await Assert.That(added.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(body).DoesNotContain(key); // clients get the entry's ID, never the key
        var photo = JsonElement.Parse(body).GetProperty("timeline").EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "Photo").GetProperty("id").GetGuid();

        using var other = Client(home.Api, "buyer", TestTokens.OtherBuyer);
        using var stolen = await other.GetAsync($"/v2/snags/{snag}/photos/{photo}/url", cancellationToken);
        using var otherSite = await home.OtherSiteManager.GetAsync($"/v2/snags/{snag}/photos/{photo}/url", cancellationToken);
        using var mine = await home.Buyer.GetAsync($"/v2/snags/{snag}/photos/{photo}/url", cancellationToken);
        using var staff = await home.SiteManager.GetAsync($"/v2/snags/{snag}/photos/{photo}/url", cancellationToken);
        Console.WriteLine($"PHOTO URL other buyer {(int)stolen.StatusCode}, other site manager {(int)otherSite.StatusCode}, buyer {(int)mine.StatusCode}, site manager {(int)staff.StatusCode}");
        await Assert.That(stolen.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(otherSite.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        await Assert.That(mine.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(staff.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(signer.Signed).IsEquivalentTo(new[] { key, key }); // only the two allowed callers caused a signature
    }
}
