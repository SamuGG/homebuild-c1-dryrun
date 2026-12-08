using System.Collections.Concurrent;

using Amazon.Lambda.SQSEvents;

using HomeBuild.Notifications.Lambda;

namespace HomeBuild.Notifications.Tests;

/// <summary>C9 Lab 6: the Lambda's handler, without Lambda or S3.</summary>
public sealed class NotificationHandlerTests
{
    private static readonly Guid Tenant = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");
    private static readonly Guid Unit = Guid.Parse("0199a4f0-0000-7000-8001-000000000002");

    private sealed class MemoryStore : INotificationStore
    {
        public ConcurrentDictionary<string, string> Objects { get; } = new();

        public int Puts;

        public Task PutAsync(string key, string json, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Puts);
            Objects[key] = json;
            return Task.CompletedTask;
        }
    }

    private static SQSEvent.SQSMessage Message(string sqsId, Guid messageId, string body, string type = "MilestoneCompleted") => new()
    {
        MessageId = sqsId,
        Body = body,
        MessageAttributes = new Dictionary<string, SQSEvent.MessageAttribute>
        {
            ["message_id"] = new() { DataType = "String", StringValue = messageId.ToString() },
            ["type"] = new() { DataType = "String", StringValue = type },
        },
    };

    private static string Body(Guid? unit = null) =>
        $$"""{"tenantId":"{{Tenant}}","unitId":"{{unit ?? Unit}}","milestone":"Roof","completedAt":"2026-12-06T12:00:00Z","version":3}""";

    [Test]
    public async Task Partial_batch_failure_retries_only_failed_message(CancellationToken cancellationToken)
    {
        var store = new MemoryStore();
        var batch = new SQSEvent
        {
            Records =
            [
                Message("sqs-1", Guid.CreateVersion7(), Body()),
                Message("sqs-2", Guid.CreateVersion7(), """{"tenantId":"not-a-guid"}"""),
                Message("sqs-3", Guid.CreateVersion7(), Body()),
            ],
        };

        var response = await new NotificationHandler(store).HandleAsync(batch, cancellationToken);

        await Assert.That(response.BatchItemFailures.Select(f => f.ItemIdentifier)).IsEquivalentTo(["sqs-2"]);
        await Assert.That(store.Objects.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Duplicate_message_writes_one_object(CancellationToken cancellationToken)
    {
        var store = new MemoryStore();
        var messageId = Guid.CreateVersion7();
        var handler = new NotificationHandler(store);

        // SQS redelivers with a new receipt (and here a new SQS message ID); the event's message_id stays the same.
        await handler.HandleAsync(new SQSEvent { Records = [Message("sqs-1", messageId, Body())] }, cancellationToken);
        await handler.HandleAsync(new SQSEvent { Records = [Message("sqs-2", messageId, Body())] }, cancellationToken);

        await Assert.That(store.Puts).IsEqualTo(2);
        await Assert.That(store.Objects.Keys).IsEquivalentTo([$"notifications/{Tenant}/units/{Unit}/{messageId}.json"]);
    }

    [Test]
    public async Task Object_carries_type_and_event(CancellationToken cancellationToken)
    {
        var store = new MemoryStore();
        var messageId = Guid.CreateVersion7();

        await new NotificationHandler(store).HandleAsync(new SQSEvent { Records = [Message("sqs-1", messageId, Body(), "ContractIssued")] }, cancellationToken);

        var json = store.Objects.Values.Single();
        await Assert.That(json).Contains("\"type\":\"ContractIssued\"");
        await Assert.That(json).Contains("\"milestone\":\"Roof\"");
    }
}