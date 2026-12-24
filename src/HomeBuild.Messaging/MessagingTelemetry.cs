using System.Diagnostics;

namespace HomeBuild.Messaging;

/// <summary>
/// Spans for the outbox relay (one per published message) and the queue consumers (one per handled message),
/// tagged with the message ID and type. ServiceDefaults registers <see cref="SourceName"/>. The trace context doesn't cross
/// SNS and SQS yet: a consumer's span starts a trace of its own.
/// </summary>
public static class MessagingTelemetry
{
    public const string SourceName = "HomeBuild.Messaging";

    public const string MessageIdTag = "messaging.message.id";
    public const string MessageTypeTag = "homebuild.message.type";

    public const string OutboxAge = "homebuild.outbox.oldest_unpublished.age";
    public const string ModuleTag = "homebuild.module";

    internal static readonly ActivitySource Source = new(SourceName);

    internal static Activity? StartPublish(Guid messageId, string type) =>
        Source.StartActivity($"publish {type}", ActivityKind.Producer)
            ?.SetTag(MessageIdTag, messageId.ToString())
            .SetTag(MessageTypeTag, type);

    /// <summary>A new trace: nothing upstream is known until the message carries its context.</summary>
    internal static Activity? StartProcess(ReceivedMessage message, string queue)
    {
        Activity.Current = null;
        return Source.StartActivity($"process {message.Type}", ActivityKind.Consumer, parentContext: default)
            ?.SetTag(MessageIdTag, message.MessageId.ToString())
            .SetTag(MessageTypeTag, message.Type)
            .SetTag("messaging.destination.name", queue)
            .SetTag("homebuild.message.receive_count", message.ReceiveCount);
    }
}