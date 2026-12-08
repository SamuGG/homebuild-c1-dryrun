using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

namespace HomeBuild.Workers.Tests;

/// <summary>C11 Lab 6: the contract consumer's span (from QueueConsumer), seen by an ActivityListener.</summary>
[ClassDataSource<WorkerFixture>(Shared = SharedType.PerTestSession)]
public sealed class ConsumerTraceTests(WorkerFixture fixture)
{
    private static readonly Guid Tenant = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");

    [Test]
    public async Task Consumer_span_carries_the_message_type(CancellationToken cancellationToken)
    {
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MessagingTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(listener);

        await using var worker = await fixture.NewWorkerAsync();
        var messageId = Guid.CreateVersion7();
        await worker.Bus.PublishAsync(messageId, MessageTypes.DepositPaid, JsonSerializer.Serialize(
            new DepositPaidMessage(Tenant, Guid.CreateVersion7(), Guid.CreateVersion7(), 100_000, "gbp", "cs_test", DateTimeOffset.UtcNow),
            MessageJson.Options), cancellationToken);

        await worker.Consumer.StartAsync(cancellationToken);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        Activity? span = null;
        while (span is null && DateTimeOffset.UtcNow < deadline)
        {
            span = spans.FirstOrDefault(s => (string?)s.GetTagItem(MessagingTelemetry.MessageIdTag) == messageId.ToString());
            await Task.Delay(50, cancellationToken);
        }

        await worker.Consumer.StopAsync(cancellationToken);

        await Assert.That(span).IsNotNull();
        await Assert.That(span!.GetTagItem(MessagingTelemetry.MessageTypeTag)).IsEqualTo(MessageTypes.DepositPaid);
        await Assert.That(span.Kind).IsEqualTo(ActivityKind.Consumer);
        // The context doesn't cross the queue yet: the consumer's span is the root of its own trace (C14 links them).
        await Assert.That(span.ParentSpanId).IsEqualTo(default(ActivitySpanId));
    }
}