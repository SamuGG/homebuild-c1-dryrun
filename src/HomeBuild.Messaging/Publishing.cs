using Amazon;
using Amazon.Runtime;
using Amazon.Runtime.Credentials;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;

namespace HomeBuild.Messaging;

/// <summary>One outbox row, published with its ID, type and trace context as message attributes (the filter policies route on type).</summary>
public interface IMessagePublisher
{
    Task PublishAsync(Guid messageId, string type, string payload, string? traceParent, CancellationToken cancellationToken);
}

public sealed class MessagingOptions
{
    /// <summary>The <c>HomeBuild-Messaging</c> topic. Unset: the in-memory bus (tests, CI, a machine without AWS).</summary>
    public string? TopicArn { get; set; }

    /// <summary><c>homebuild-api-messaging</c>, assumed by the API.</summary>
    public string? RoleArn { get; set; }

    public string Region { get; set; } = "eu-west-2";

    /// <summary>The payments queue the API consumes; with no URL the in-memory queue of that name.</summary>
    public string? PaymentsQueueUrl { get; set; }

    /// <summary>The extras queue the API consumes; with no URL the in-memory queue of that name.</summary>
    public string? ExtrasQueueUrl { get; set; }

    public TimeSpan RelayInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>False: the relays are registered but don't run on their own (tests drive them batch by batch).</summary>
    public bool RelayEnabled { get; set; } = true;

    public bool UsesAws => !string.IsNullOrEmpty(TopicArn);
}

/// <summary>Credentials of the configured role, refreshed by the SDK before they expire; the caller's own without a role.</summary>
public static class MessagingCredentials
{
    public static AWSCredentials For(MessagingOptions options) =>
        string.IsNullOrEmpty(options.RoleArn)
            ? DefaultAWSCredentialsIdentityResolver.GetCredentials()
            : new AssumeRoleAWSCredentials(DefaultAWSCredentialsIdentityResolver.GetCredentials(), options.RoleArn, "homebuild-api-messaging",
                new AssumeRoleAWSCredentialsOptions { DurationSeconds = 3600 });
}

public sealed class SnsMessagePublisher(MessagingOptions options) : IMessagePublisher, IDisposable
{
    private readonly AmazonSimpleNotificationServiceClient sns = new(MessagingCredentials.For(options), RegionEndpoint.GetBySystemName(options.Region));

    public Task PublishAsync(Guid messageId, string type, string payload, string? traceParent, CancellationToken cancellationToken)
    {
        var request = new PublishRequest
        {
            TopicArn = options.TopicArn,
            Message = payload,
            MessageAttributes = new()
            {
                ["message_id"] = new() { DataType = "String", StringValue = messageId.ToString() },
                ["type"] = new() { DataType = "String", StringValue = type },
            },
        };
        // SNS refuses an attribute with an empty value.
        if (!string.IsNullOrEmpty(traceParent))
        {
            request.MessageAttributes[MessagingTelemetry.TraceParentAttribute] = new() { DataType = "String", StringValue = traceParent };
        }

        return sns.PublishAsync(request, cancellationToken);
    }

    public void Dispose() => sns.Dispose();
}