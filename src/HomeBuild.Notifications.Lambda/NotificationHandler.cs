using System.Diagnostics;
using System.Text.Json;

using Amazon.Lambda.SQSEvents;

namespace HomeBuild.Notifications.Lambda;

/// <summary>Where a notification goes. S3 in AWS; in memory in the unit tests.</summary>
internal interface INotificationStore
{
    Task PutAsync(string key, string json, CancellationToken cancellationToken);
}

/// <summary>
/// The notifications consumer. One object per message at <c>notifications/{tenantId}/units/{unitId}/{messageId}.json</c>:
/// the message ID as the key makes it idempotent (a duplicate overwrites the same object). Partial batch responses: a failing
/// message is reported on its own, so its batch-mates aren't processed again.
/// The function exports no spans: its log lines carry the message's trace ID, so a search for a trace finds them.
/// </summary>
internal sealed class NotificationHandler(INotificationStore store, TextWriter log)
{
    public async Task<SQSBatchResponse> HandleAsync(SQSEvent batch, CancellationToken cancellationToken)
    {
        var failures = new List<SQSBatchResponse.BatchItemFailure>();
        foreach (var record in batch.Records ?? [])
        {
            var trace = TraceId(record);
            try
            {
                var notification = Read(record);
                await store.PutAsync(notification.Key, notification.Json, cancellationToken);
                await log.WriteLineAsync($"Message {record.MessageId} stored, trace {trace}".AsMemory(), cancellationToken);
            }
#pragma warning disable CA1031 // Any failure of one message is reported for that message alone; Lambda logs it.
            catch (Exception e)
#pragma warning restore CA1031
            {
                // Not the caller's token: a cancelled batch must still say which message failed.
                await Console.Error.WriteLineAsync($"Message {record.MessageId} failed, trace {trace}: {e.GetType().Name}: {e.Message}".AsMemory(), CancellationToken.None);
                failures.Add(new SQSBatchResponse.BatchItemFailure { ItemIdentifier = record.MessageId });
            }
        }

        return new SQSBatchResponse(failures);
    }

    /// <summary>The SNS subscription uses raw delivery: the body is the event, the type and message ID are attributes.</summary>
    internal static (string Key, string Json) Read(SQSEvent.SQSMessage record)
    {
        var messageId = Attribute(record, "message_id") is { } id && Guid.TryParse(id, out var parsed) ? parsed
            : throw new InvalidOperationException("No message_id attribute.");
        var type = Attribute(record, "type") ?? throw new InvalidOperationException("No type attribute.");
        using var body = JsonDocument.Parse(record.Body);
        var tenantId = GuidOf(body.RootElement, "tenantId");
        var unitId = GuidOf(body.RootElement, "unitId");
        var json = JsonSerializer.Serialize(new Notification(messageId, type, tenantId, unitId, body.RootElement.Clone()), NotificationJson.Default.Notification);
        return ($"notifications/{tenantId}/units/{unitId}/{messageId}.json", json);
    }

    /// <summary>"none" when the message has no context, or a broken one: that never stops a notification.</summary>
    private static string TraceId(SQSEvent.SQSMessage record) =>
        ActivityContext.TryParse(Attribute(record, "traceparent"), traceState: null, out var context) ? context.TraceId.ToString() : "none";

    private static string? Attribute(SQSEvent.SQSMessage record, string name) =>
        record.MessageAttributes?.TryGetValue(name, out var value) == true ? value.StringValue : null;

    private static Guid GuidOf(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.TryGetGuid(out var guid) && guid != Guid.Empty ? guid
            : throw new InvalidOperationException($"No {name} in the message body.");
}

/// <summary>What My Home reads: the event as published, with its type and message ID.</summary>
internal sealed record Notification(Guid MessageId, string Type, Guid TenantId, Guid UnitId, JsonElement Event);