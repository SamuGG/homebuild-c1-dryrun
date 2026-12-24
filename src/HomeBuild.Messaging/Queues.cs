using System.Collections.Concurrent;
using System.Threading.Channels;

using Amazon;
using Amazon.SQS;
using Amazon.SQS.Model;

using HomeBuild.Messaging.Contracts;

namespace HomeBuild.Messaging;

/// <summary>A received message. <see cref="MessageId"/> is the outbox row's ID (the <c>message_id</c> attribute), not SQS's.</summary>
public sealed record ReceivedMessage(string ReceiptHandle, Guid MessageId, string Type, string Body, int ReceiveCount, string? TraceParent = null);

/// <summary>The SQS operations a consumer uses, so CI can run consumers on the in-memory bus.</summary>
public interface IQueueClient
{
    Task<IReadOnlyList<ReceivedMessage>> ReceiveAsync(string queue, int maxMessages, TimeSpan wait, CancellationToken cancellationToken);

    Task DeleteAsync(string queue, string receiptHandle, CancellationToken cancellationToken);

    Task ChangeVisibilityAsync(string queue, string receiptHandle, TimeSpan visibility, CancellationToken cancellationToken);

    /// <summary>ApproximateNumberOfMessages (lags by up to a minute on SQS).</summary>
    Task<int> ApproximateDepthAsync(string queue, CancellationToken cancellationToken);
}

public sealed class SqsQueueClient(MessagingOptions options) : IQueueClient, IDisposable
{
    private readonly AmazonSQSClient sqs = new(MessagingCredentials.For(options), RegionEndpoint.GetBySystemName(options.Region));

    public async Task<IReadOnlyList<ReceivedMessage>> ReceiveAsync(string queue, int maxMessages, TimeSpan wait, CancellationToken cancellationToken)
    {
        var response = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queue,
            MaxNumberOfMessages = maxMessages,
            WaitTimeSeconds = (int)wait.TotalSeconds,
            MessageAttributeNames = ["All"],
            MessageSystemAttributeNames = ["ApproximateReceiveCount"],
        }, cancellationToken);
        return [.. (response.Messages ?? []).Select(m => new ReceivedMessage(
            m.ReceiptHandle,
            m.MessageAttributes?.TryGetValue("message_id", out var id) == true && Guid.TryParse(id.StringValue, out var parsed) ? parsed : Guid.Empty,
            m.MessageAttributes?.TryGetValue("type", out var type) == true ? type.StringValue : "",
            m.Body,
            m.Attributes?.TryGetValue("ApproximateReceiveCount", out var count) == true ? int.Parse(count, System.Globalization.CultureInfo.InvariantCulture) : 1,
            m.MessageAttributes?.TryGetValue(MessagingTelemetry.TraceParentAttribute, out var context) == true ? context.StringValue : null))];
    }

    public Task DeleteAsync(string queue, string receiptHandle, CancellationToken cancellationToken) =>
        sqs.DeleteMessageAsync(queue, receiptHandle, cancellationToken);

    public Task ChangeVisibilityAsync(string queue, string receiptHandle, TimeSpan visibility, CancellationToken cancellationToken) =>
        sqs.ChangeMessageVisibilityAsync(queue, receiptHandle, (int)visibility.TotalSeconds, cancellationToken);

    public async Task<int> ApproximateDepthAsync(string queue, CancellationToken cancellationToken)
    {
        var attributes = await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queue, AttributeNames = ["ApproximateNumberOfMessages"] }, cancellationToken);
        return attributes.ApproximateNumberOfMessages;
    }

    public void Dispose() => sqs.Dispose();
}

/// <summary>
/// SNS and SQS in memory, for tests and CI. Routes by type as the stack's filter policies do (docs/messaging.md).
/// A received message is in flight until deleted; changing its visibility hides it for that long, then returns it (0: at once).
/// As the stack's redrive policy: a message received more than <see cref="MaxReceiveCount"/> times moves to <c>{queue}-dlq</c>.
/// Queues are named <c>homebuild-{name}</c> as in AWS.
/// </summary>
public sealed class InMemoryMessageBus : IMessagePublisher, IQueueClient
{
    public static readonly IReadOnlyDictionary<string, string[]> Routes = new Dictionary<string, string[]>
    {
        [MessageTypes.DepositPaid] = ["homebuild-contracts"],
        [MessageTypes.MilestoneCompleted] = ["homebuild-payments", "homebuild-notifications", "homebuild-extras"],
        [MessageTypes.ContractIssued] = ["homebuild-notifications"],
        [MessageTypes.ReservationExpired] = ["homebuild-notifications"],
        [MessageTypes.ExtrasUnlocked] = ["homebuild-notifications"],
        [MessageTypes.ExtrasPaid] = ["homebuild-notifications"],
        [MessageTypes.SnagAcknowledgementOverdue] = ["homebuild-notifications"],
        [MessageTypes.SnagVisitTomorrow] = ["homebuild-notifications"],
    };

    private readonly ConcurrentDictionary<string, Channel<Envelope>> queues = new();
    private readonly ConcurrentDictionary<string, (string Queue, Envelope Envelope)> inFlight = new();
    private readonly ConcurrentQueue<(Guid MessageId, string Type, string Payload)> published = new();

    private int deleted;

    public const int MaxReceiveCount = 5;

    /// <summary>SQS's StartMessageMoveTask: every message in <c>{queue}-dlq</c> back to the queue, receive count reset.</summary>
    public int Redrive(string queue)
    {
        var moved = 0;
        while (Queue(queue + "-dlq").Reader.TryRead(out var envelope))
        {
            Queue(queue).Writer.TryWrite(envelope with { ReceiveCount = 0 });
            moved++;
        }

        return moved;
    }

    /// <summary>Messages waiting in the queue (not received, or released).</summary>
    public int Waiting(string queue) => Queue(queue).Reader.Count;

    /// <summary>Messages received from the queue and neither deleted nor released.</summary>
    public int InFlight(string queue) => inFlight.Values.Count(m => m.Queue == queue);

    public int Deleted => Volatile.Read(ref deleted);

    /// <summary>Every publish, in order, duplicates included.</summary>
    public IReadOnlyCollection<(Guid MessageId, string Type, string Payload)> Published => published;

    /// <summary>A message sent straight to a queue with no attributes, as EventBridge Scheduler's SQS target does.</summary>
    public void Send(string queue, string body) => Queue(queue).Writer.TryWrite(new Envelope(Guid.Empty, "", body, null, 0));

    public Task PublishAsync(Guid messageId, string type, string payload, string? traceParent, CancellationToken cancellationToken)
    {
        published.Enqueue((messageId, type, payload));
        foreach (var queue in Routes.GetValueOrDefault(type, []))
        {
            Queue(queue).Writer.TryWrite(new Envelope(messageId, type, payload, traceParent, 0));
        }

        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<ReceivedMessage>> ReceiveAsync(string queue, int maxMessages, TimeSpan wait, CancellationToken cancellationToken)
    {
        var reader = Queue(queue).Reader;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(wait);
        try
        {
            await reader.WaitToReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return [];
        }

        var received = new List<ReceivedMessage>();
        while (received.Count < maxMessages && reader.TryRead(out var envelope))
        {
            if (envelope.ReceiveCount >= MaxReceiveCount)
            {
                // The redrive policy: the next receive would exceed maxReceiveCount, so SQS moves it instead.
                Queue(queue + "-dlq").Writer.TryWrite(envelope);
                continue;
            }

            var handle = Guid.NewGuid().ToString();
            envelope = envelope with { ReceiveCount = envelope.ReceiveCount + 1 };
            inFlight[handle] = (queue, envelope);
            received.Add(new ReceivedMessage(handle, envelope.MessageId, envelope.Type, envelope.Payload, envelope.ReceiveCount, envelope.TraceParent));
        }

        return received;
    }

    public Task DeleteAsync(string queue, string receiptHandle, CancellationToken cancellationToken)
    {
        if (inFlight.TryRemove(receiptHandle, out _))
        {
            Interlocked.Increment(ref deleted);
        }

        return Task.CompletedTask;
    }

    public Task ChangeVisibilityAsync(string queue, string receiptHandle, TimeSpan visibility, CancellationToken cancellationToken)
    {
        if (visibility <= TimeSpan.Zero)
        {
            if (inFlight.TryRemove(receiptHandle, out var message))
            {
                Queue(message.Queue).Writer.TryWrite(message.Envelope);
            }

            return Task.CompletedTask;
        }

        // Hidden for that long (a later change or a delete wins), then back in the queue.
        var version = Interlocked.Increment(ref visibilityVersion);
        hiddenUntil[receiptHandle] = version;
        _ = Task.Delay(visibility, CancellationToken.None).ContinueWith(delayed =>
        {
            if (hiddenUntil.TryGetValue(receiptHandle, out var current) && current == version && inFlight.TryRemove(receiptHandle, out var message))
            {
                hiddenUntil.TryRemove(receiptHandle, out _);
                Queue(message.Queue).Writer.TryWrite(message.Envelope);
            }
        }, TaskScheduler.Default);
        return Task.CompletedTask;
    }

    private readonly ConcurrentDictionary<string, long> hiddenUntil = new();
    private long visibilityVersion;

    public Task<int> ApproximateDepthAsync(string queue, CancellationToken cancellationToken) => Task.FromResult(Waiting(queue));

    private Channel<Envelope> Queue(string name) => queues.GetOrAdd(name, _ => Channel.CreateUnbounded<Envelope>());

    private sealed record Envelope(Guid MessageId, string Type, string Payload, string? TraceParent, int ReceiveCount);
}