using System.Collections.Concurrent;
using System.Diagnostics;

using HomeBuild.Api.Modules.Construction;
using HomeBuild.Messaging;

using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>C11 Lab 6: the outbox relay's spans, seen by an ActivityListener as the OpenTelemetry exporter would see them.</summary>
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
}