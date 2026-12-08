using System.Text.Json.Serialization;

using Amazon.Lambda.Core;
using Amazon.Lambda.RuntimeSupport;
using Amazon.Lambda.Serialization.SystemTextJson;
using Amazon.Lambda.SQSEvents;
using Amazon.S3;
using Amazon.S3.Model;

using HomeBuild.Notifications.Lambda;

// C9 Lab 6: a custom runtime (provided.al2023), so the function runs its own bootstrap loop. Clients are created once, outside
// the handler, and reused by every invocation of this instance.
// C11 Lab 2: NOTIFICATIONS_STORE=console runs the image outside Lambda (under the Runtime Interface Emulator) with no AWS
// credentials: each notification is written to standard output instead of S3. In Lambda the variable is unset.
INotificationStore store;
if (Environment.GetEnvironmentVariable("NOTIFICATIONS_STORE") == "console")
{
    store = new ConsoleNotificationStore();
}
else
{
    var bucket = Environment.GetEnvironmentVariable("BUCKET_NAME") ?? throw new InvalidOperationException("BUCKET_NAME is not set.");
    store = new S3NotificationStore(new AmazonS3Client(), bucket);
}

var handler = new NotificationHandler(store);

await LambdaBootstrapBuilder.Create<SQSEvent, SQSBatchResponse>(
        (batch, context) => handler.HandleAsync(batch, CancellationToken.None),
        new SourceGeneratorLambdaJsonSerializer<LambdaJson>())
    .Build()
    .RunAsync();

/// <summary>Source-generated JSON for the runtime's event and response: Native AOT has no reflection-based serialisation.</summary>
[JsonSerializable(typeof(SQSEvent))]
[JsonSerializable(typeof(SQSBatchResponse))]
internal sealed partial class LambdaJson : JsonSerializerContext;

namespace HomeBuild.Notifications.Lambda
{
    /// <summary>Source-generated JSON for what the function writes.</summary>
    [JsonSerializable(typeof(Notification))]
    [JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)]
    internal sealed partial class NotificationJson : JsonSerializerContext;

    internal sealed class S3NotificationStore(IAmazonS3 s3, string bucket) : INotificationStore
    {
        public Task PutAsync(string key, string json, CancellationToken cancellationToken) =>
            s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = json, ContentType = "application/json" }, cancellationToken);
    }

    /// <summary>C11 Lab 2: for the local image test only (see Program).</summary>
    internal sealed class ConsoleNotificationStore : INotificationStore
    {
        public Task PutAsync(string key, string json, CancellationToken cancellationToken) =>
            Console.Out.WriteLineAsync($"notification {key} {json}".AsMemory(), cancellationToken);
    }
}