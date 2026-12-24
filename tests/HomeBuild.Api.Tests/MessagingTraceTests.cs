using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;

using HomeBuild.Api.Modules.Construction;
using HomeBuild.Messaging;
using HomeBuild.Testing;

using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>One trace from the request, through the outbox and the queue, to each consumer.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class MessagingTraceTests(PostgresFixture postgres)
{
    [Test]
    public async Task Relay_publish_creates_a_span_with_the_message_id(CancellationToken cancellationToken)
    {
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MessagingTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(listener);

        var publisher = new OutboxTests.RecordingPublisher();
        using var api = await postgres.NewApiAsync(web => web.ConfigureTestServices(s => s.AddSingleton<IMessagePublisher>(publisher)));
        var ids = await OutboxTests.InsertOutboxRowsAsync(api.ConnectionString, 2, cancellationToken);
        await api.Services.GetRequiredService<OutboxRelay<ConstructionDbContext>>().PublishBatchAsync(cancellationToken);

        // The listener is process-wide and tests run in parallel: look only at this test's messages.
        foreach (var id in ids)
        {
            var span = spans.SingleOrDefault(s => (string?)s.GetTagItem(MessagingTelemetry.MessageIdTag) == id.ToString());
            await Assert.That(span).IsNotNull();
            await Assert.That(span!.Kind).IsEqualTo(ActivityKind.Producer);
            await Assert.That(span.GetTagItem(MessagingTelemetry.MessageTypeTag)).IsEqualTo("MilestoneCompleted");
        }
    }

    private static async Task CompleteRoofAsync(HttpClient client, SpanCapture capture, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/v2/units/{MilestoneEventTests.Plot2}/milestones/Roof/complete") { Content = JsonContent.Create(new { }) };
        request.Headers.Add("traceparent", capture.TraceParent);
        using var response = await client.SendAsync(request, cancellationToken);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    [AsStaff("site-manager", Sub = TestTokens.SiteManagerA)]
    public async Task Published_message_carries_the_request_trace(CancellationToken cancellationToken)
    {
        using var capture = new SpanCapture();
        var publisher = new OutboxTests.RecordingPublisher();
        using var api = await postgres.NewApiAsync(web => web.ConfigureTestServices(s => s.AddSingleton<IMessagePublisher>(publisher)));
        using var client = api.CreateClient();
        await CompleteRoofAsync(client, capture, cancellationToken);

        await api.Services.GetRequiredService<OutboxRelay<ConstructionDbContext>>().PublishBatchAsync(cancellationToken);

        var request = capture.Named("CompleteMilestone").Single();
        var publish = capture.Named("publish MilestoneCompleted").Single();
        await Assert.That(publish.ParentSpanId).IsEqualTo(request.SpanId);
        await Assert.That(publisher.TraceParents.Values.Single()).IsEqualTo(publish.Id);
    }

    [Test]
    [AsStaff("site-manager", Sub = TestTokens.SiteManagerA)]
    public async Task Consumer_span_joins_the_publishers_trace(CancellationToken cancellationToken)
    {
        using var capture = new SpanCapture();
        using var api = await postgres.NewApiAsync(OutboxTests.RelayOn);
        using var client = api.CreateClient();
        await CompleteRoofAsync(client, capture, cancellationToken);

        // Payments reads its queue in its own loop, Extras through the shared consumer: both must join.
        var consumed = await OutboxTests.EventuallyAsync(() => Task.FromResult(capture.Named("process MilestoneCompleted")), s => s.Count >= 2, cancellationToken);

        var publish = capture.Named("publish MilestoneCompleted").Single();
        await Assert.That(consumed.Select(s => $"{s.GetTagItem("messaging.destination.name")}")).IsEquivalentTo(["homebuild-payments", "homebuild-extras"]);
        await Assert.That(consumed.Select(s => s.ParentSpanId).Distinct()).IsEquivalentTo([publish.SpanId]);
    }

    [Test]
    public async Task Each_row_of_a_batch_is_published_in_its_own_trace(CancellationToken cancellationToken)
    {
        using var capture = new SpanCapture();
        using var other = new SpanCapture();
        var publisher = new OutboxTests.RecordingPublisher();
        using var api = await postgres.NewApiAsync(web => web.ConfigureTestServices(s => s.AddSingleton<IMessagePublisher>(publisher)));
        var ids = await OutboxTests.InsertOutboxRowsAsync(api.ConnectionString, 4, cancellationToken);
        // The rows without a usable context come straight after one that has it: they must not inherit it.
        string?[] contexts = [capture.TraceParent, null, "nonsense", other.TraceParent];
        await using (var connection = new NpgsqlConnection(api.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("""
                UPDATE construction.outbox_messages o SET traceparent = t.context
                FROM unnest(@ids, @contexts) AS t(id, context) WHERE o.id = t.id
                """, connection);
            command.Parameters.AddWithValue("ids", ids.ToArray());
            command.Parameters.AddWithValue("contexts", contexts);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await Assert.That(await api.Services.GetRequiredService<OutboxRelay<ConstructionDbContext>>().PublishBatchAsync(cancellationToken)).IsEqualTo(4);

        var traces = ids.Select(id => ActivityContext.Parse(publisher.TraceParents[id]!, null).TraceId).ToList();
        await Assert.That(traces[0]).IsEqualTo(capture.TraceId);
        await Assert.That(traces[3]).IsEqualTo(other.TraceId);
        await Assert.That(traces.Distinct().Count()).IsEqualTo(4);
    }
}