using System.Diagnostics;

namespace HomeBuild.Messaging;

/// <summary>
/// Spans for the outbox relay (one per published message) and the queue consumers (one per handled message),
/// tagged with the message ID and type. ServiceDefaults registers <see cref="SourceName"/>. The trace context travels in the
/// outbox row, then in the message's <see cref="TraceParentAttribute"/>, so a request and its consumers share one trace.
/// </summary>
public static class MessagingTelemetry
{
    public const string SourceName = "HomeBuild.Messaging";

    public const string MessageIdTag = "messaging.message.id";
    public const string MessageTypeTag = "homebuild.message.type";

    public const string OutboxAge = "homebuild.outbox.oldest_unpublished.age";
    public const string ModuleTag = "homebuild.module";

    /// <summary>The message attribute that carries the W3C trace context.</summary>
    public const string TraceParentAttribute = "traceparent";

    internal static readonly ActivitySource Source = new(SourceName);

    /// <summary>
    /// One look for work. A root span of its own, whose name tells the sampler (ServiceDefaults' <c>QuietPolls</c>) to drop
    /// it with everything inside: an idle system would otherwise record a trace of nothing every second.
    /// </summary>
    public static Activity? StartPoll(string what)
    {
        Activity.Current = null;
        return Source.StartActivity($"poll {what}");
    }

    /// <summary>A child of the work that wrote the row, which has usually finished long ago.</summary>
    internal static Activity? StartPublish(OutboxMessage message) =>
        StartFrom(message.TraceParent, $"publish {message.Type}", ActivityKind.Producer)
            ?.SetTag(MessageIdTag, message.Id.ToString())
            .SetTag(MessageTypeTag, message.Type);

    /// <summary>A child of the publish that sent the message.</summary>
    public static Activity? StartProcess(ReceivedMessage message, string queue)
    {
        ArgumentNullException.ThrowIfNull(message);
        return StartFrom(message.TraceParent, $"process {message.Type}", ActivityKind.Consumer)
            ?.SetTag(MessageIdTag, message.MessageId.ToString())
            .SetTag(MessageTypeTag, message.Type)
            .SetTag("messaging.destination.name", QueueName(queue))
            .SetTag("homebuild.message.receive_count", message.ReceiveCount);
    }

    /// <summary>On AWS a queue is known by its URL, which holds the account ID; its last segment is the name.</summary>
    private static string QueueName(string queue) => queue[(queue.LastIndexOf('/') + 1)..];

    /// <summary>
    /// Telemetry never decides whether a message is processed: a missing or broken context starts a new trace. Without a
    /// parent, StartActivity would take <see cref="Activity.Current"/>, which in a loop over messages can be another
    /// message's work, so that is cleared first.
    /// </summary>
    private static Activity? StartFrom(string? traceParent, string name, ActivityKind kind)
    {
        Activity.Current = null;
        ActivityContext.TryParse(traceParent, traceState: null, isRemote: true, out var parent);
        return Source.StartActivity(name, kind, parent);
    }
}