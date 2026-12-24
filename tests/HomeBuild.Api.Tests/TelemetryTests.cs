using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;

using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Messaging;
using HomeBuild.ServiceDefaults;
using HomeBuild.Testing;

using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace HomeBuild.Api.Tests;

/// <summary>What HomeBuild records about its own work: spans per operation, and metrics.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class TelemetryTests(PostgresFixture postgres)
{
    private const string Plot2 = MilestoneEventTests.Plot2;

    // Everything the tests below capture, for No_attribute_holds_personal_data.
    private static readonly ConcurrentQueue<KeyValuePair<string, object?>> Captured = new();
    private static readonly ConcurrentQueue<string> People = new();

    private static async Task<HttpStatusCode> PostAsync(HttpClient client, string url, object body, string traceParent, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("traceparent", traceParent);
        using var response = await client.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }

    private static Task<HttpStatusCode> ReserveAsync(HttpClient client, string unit, decimal deposit, SpanCapture capture, CancellationToken cancellationToken)
    {
        var buyer = Guid.CreateVersion7();
        People.Enqueue(buyer.ToString());
        return PostAsync(client, $"/v1/units/{unit}/reservations", new { buyerId = buyer, deposit, currency = "GBP" }, capture.TraceParent, cancellationToken);
    }

    private static void Keep(SpanCapture capture)
    {
        foreach (var tag in capture.Spans.SelectMany(s => s.TagObjects))
        {
            Captured.Enqueue(tag);
        }
    }

    [Test]
    [Arguments(Plot2, 1_000, HttpStatusCode.Created, "reserved")]
    [Arguments(Plot2, 1, HttpStatusCode.UnprocessableEntity, "rejected")]
    [Arguments("0199a4f0-0000-7000-8001-0000000000ff", 1_000, HttpStatusCode.NotFound, "not_found")]
    public async Task Reserve_emits_a_span_with_its_outcome(string unit, int deposit, HttpStatusCode status, string outcome, CancellationToken cancellationToken)
    {
        using var capture = new SpanCapture();
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();

        await Assert.That(await ReserveAsync(client, unit, deposit, capture, cancellationToken)).IsEqualTo(status);

        Keep(capture);
        var span = capture.Named("Reserve").Single();
        using (Assert.Multiple())
        {
            await Assert.That(span.GetTagItem(HomeBuildTelemetry.Outcome)).IsEqualTo(outcome);
            await Assert.That(span.GetTagItem(HomeBuildTelemetry.UnitId)).IsEqualTo(unit);
            await Assert.That(span.GetTagItem(HomeBuildTelemetry.TenantId)).IsEqualTo(HomeBuild.Api.Tenancy.Tenants.Demo.ToString());
            await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Unset);
        }
    }

    [Test]
    public async Task Losing_the_race_is_not_an_error_span(CancellationToken cancellationToken)
    {
        // Another writer changes the unit between this request's read and its save: the race is lost at the last moment.
        using var capture = new SpanCapture();
        var database = await postgres.NewDatabaseAsync();
        using var api = new ApiFactory(database, await postgres.AppConnectionStringAsync(database), b => b.ConfigureServices(s =>
            s.ConfigureDbContext<SalesDbContext>(o => o.AddInterceptors(new ConcurrencyTests.TouchUnitBeforeSave(database)))));
        using var client = api.CreateClient();

        await Assert.That(await ReserveAsync(client, Plot2, 1_000, capture, cancellationToken)).IsEqualTo(HttpStatusCode.Conflict);

        Keep(capture);
        var span = capture.Named("Reserve").Single();
        await Assert.That(span.GetTagItem(HomeBuildTelemetry.Outcome)).IsEqualTo("unit_unavailable");
        await Assert.That(span.Status).IsNotEqualTo(ActivityStatusCode.Error);
    }

    [Test]
    public async Task A_broken_reservation_is_an_error_span(CancellationToken cancellationToken)
    {
        using var capture = new SpanCapture();
        using var api = await postgres.NewApiAsync(web => web.ConfigureTestServices(s =>
            s.ConfigureDbContext<SalesDbContext>(o => o.AddInterceptors(new FailingSave()))));
        using var client = api.CreateClient();

        await Assert.That(await ReserveAsync(client, Plot2, 1_000, capture, cancellationToken)).IsEqualTo(HttpStatusCode.InternalServerError);

        Keep(capture);
        var span = capture.Named("Reserve").Single();
        await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That(span.GetTagItem("error.type")).IsEqualTo("System.InvalidOperationException");
        await Assert.That(span.StatusDescription).IsNull();
    }

    private sealed class FailingSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Failed for buyer jo@example.com");
    }

    [Test]
    public async Task Reservation_counter_counts_by_outcome(CancellationToken cancellationToken)
    {
        using var capture = new SpanCapture();
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        var counted = new ConcurrentQueue<string>();
        using var listener = new MeterListener();
        // The host's own meter factory is the meter's scope, so other tests' hosts are ignored.
        var meters = api.Services.GetRequiredService<IMeterFactory>();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "homebuild.reservations" && ReferenceEquals(instrument.Meter.Scope, meters))
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            // One label with a handful of values: every other one would multiply the time series.
            var tag = tags.ToArray().Single();
            Captured.Enqueue(tag);
            counted.Enqueue($"{tag.Key}={tag.Value} +{value}");
        });
        listener.Start();

        await Assert.That(await ReserveAsync(client, Plot2, 1, capture, cancellationToken)).IsEqualTo(HttpStatusCode.UnprocessableEntity);
        await Assert.That(await ReserveAsync(client, Plot2, 1_000, capture, cancellationToken)).IsEqualTo(HttpStatusCode.Created);
        await Assert.That(await ReserveAsync(client, Plot2, 1_000, capture, cancellationToken)).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(await ReserveAsync(client, Plot2, 1_000, capture, cancellationToken)).IsEqualTo(HttpStatusCode.Conflict);

        await Assert.That(counted).IsEquivalentTo([
            "homebuild.outcome=rejected +1", "homebuild.outcome=reserved +1",
            "homebuild.outcome=unit_unavailable +1", "homebuild.outcome=unit_unavailable +1"]);
    }

    [Test]
    [AsStaff("site-manager", Sub = TestTokens.SiteManagerA)]
    [Arguments("Roof", HttpStatusCode.OK, "completed")]
    [Arguments("Foundations", HttpStatusCode.Conflict, "wrong_state")]
    public async Task Complete_milestone_emits_a_span_with_its_outcome(string milestone, HttpStatusCode status, string outcome, CancellationToken cancellationToken)
    {
        using var capture = new SpanCapture();
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        People.Enqueue(TestTokens.SiteManagerA);

        await Assert.That(await PostAsync(client, $"/v2/units/{Plot2}/milestones/{milestone}/complete", new { }, capture.TraceParent, cancellationToken)).IsEqualTo(status);

        Keep(capture);
        var span = capture.Named("CompleteMilestone").Single();
        await Assert.That(span.GetTagItem(HomeBuildTelemetry.Outcome)).IsEqualTo(outcome);
        await Assert.That(span.GetTagItem(HomeBuildTelemetry.Milestone)).IsEqualTo(milestone);
        await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Unset);
    }

    [Test]
    public async Task Outbox_age_grows_while_nothing_is_published(CancellationToken cancellationToken)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var publisher = new SwitchedPublisher { Down = true };
        using var api = await postgres.NewApiAsync(web => web.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock).AddSingleton<IMessagePublisher>(publisher)));
        var relay = api.Services.GetRequiredService<OutboxRelay<ConstructionDbContext>>();
        var meters = api.Services.GetRequiredService<IMeterFactory>();
        double? age = null;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == MessagingTelemetry.OutboxAge && ReferenceEquals(instrument.Meter.Scope, meters))
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            var tag = tags.ToArray().Single();
            Captured.Enqueue(tag);
            age = (string?)tag.Value == "construction" ? value : age;
        });
        listener.Start();
        double? Read()
        {
            listener.RecordObservableInstruments();
            return age;
        }

        await relay.PublishBatchAsync(cancellationToken);
        await Assert.That(Read()).IsEqualTo(0d); // an empty outbox

        await OutboxTests.InsertOutboxRowsAsync(api.ConnectionString, 1, cancellationToken);
        await Assert.That(async () => await relay.PublishBatchAsync(cancellationToken)).Throws<InvalidOperationException>();
        clock.Advance(TimeSpan.FromMinutes(2));
        await Assert.That(Read()!.Value).IsBetween(110, 125); // PostgreSQL's clock stamped the row, so not exactly 120
        clock.Advance(TimeSpan.FromMinutes(3));
        await Assert.That(Read()!.Value).IsBetween(290, 305); // no new look at the outbox, and still growing

        publisher.Down = false;
        await Assert.That(await relay.PublishBatchAsync(cancellationToken)).IsEqualTo(1);
        await Assert.That(Read()).IsEqualTo(0d);
    }

    private sealed class SwitchedPublisher : IMessagePublisher
    {
        public bool Down { get; set; }

        public Task PublishAsync(Guid messageId, string type, string payload, string? traceParent, CancellationToken cancellationToken) =>
            Down ? throw new InvalidOperationException("SNS refused the publish") : Task.CompletedTask;
    }

    [Test]
    [DependsOn(nameof(Reserve_emits_a_span_with_its_outcome))]
    [DependsOn(nameof(Losing_the_race_is_not_an_error_span))]
    [DependsOn(nameof(A_broken_reservation_is_an_error_span))]
    [DependsOn(nameof(Reservation_counter_counts_by_outcome))]
    [DependsOn(nameof(Complete_milestone_emits_a_span_with_its_outcome))]
    [DependsOn(nameof(Outbox_age_grows_while_nothing_is_published))]
    public async Task No_attribute_holds_personal_data()
    {
        await Assert.That(Captured.Select(a => a.Key).Distinct()).Contains(HomeBuildTelemetry.Outcome).And.Contains(HomeBuildTelemetry.Milestone).And.Contains(MessagingTelemetry.ModuleTag);
        await Assert.That(TelemetryRules.PersonalData(Captured, People)).IsEmpty();
    }

    [Test]
    [Arguments("jo@example.com")]
    [Arguments("Jo Smith")]
    [Arguments("0199a4f0-0000-7000-9000-00000000000a")]
    public async Task The_personal_data_rule_catches(string value) =>
        await Assert.That(TelemetryRules.PersonalData([new("homebuild.note", value)], "0199a4f0-0000-7000-9000-00000000000A")).IsEquivalentTo(["homebuild.note"]);
}