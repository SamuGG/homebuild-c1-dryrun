using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using TUnit.Core.Interfaces;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C9 Lab 1 acceptance tests against the deployed HomeBuild-Messaging stack. Opt-in with HOMEBUILD_AWS_TESTS=1 and AWS credentials
/// that may publish to the topic and read every queue. The queues are shared, so one fixture publishes every event once and reads
/// each queue once; the tests assert on what it saw. Polling per test would make tests receive each other's messages repeatedly,
/// and every receive counts towards the five that move a message to the DLQ.
/// </summary>
[ClassDataSource<MessagingRoutingFixture>(Shared = SharedType.PerClass)]
public sealed class MessagingRoutingTests(MessagingRoutingFixture routing)
{
    [Test]
    public async Task DepositPaid_reaches_only_contracts() =>
        await Assert.That(routing.QueuesThatReceived("DepositPaid")).IsEquivalentTo(["homebuild-contracts"]);

    [Test]
    public async Task MilestoneCompleted_reaches_payments_and_notifications() =>
        await Assert.That(routing.QueuesThatReceived("MilestoneCompleted")).IsEquivalentTo(["homebuild-payments", "homebuild-notifications"]);
}

public sealed class MessagingRoutingFixture : IAsyncInitializer
{
    private static readonly string[] Queues = ["homebuild-contracts", "homebuild-payments", "homebuild-notifications"];
    private static readonly string[] Types = ["DepositPaid", "MilestoneCompleted"];
    private readonly Dictionary<string, List<string>> received = Types.ToDictionary(t => t, _ => new List<string>());

    public IReadOnlyList<string> QueuesThatReceived(string type)
    {
        Skip.Unless(Enabled, "Set HOMEBUILD_AWS_TESTS=1 (and AWS credentials) to run against the real topic.");
        return received[type];
    }

    private static bool Enabled => Environment.GetEnvironmentVariable("HOMEBUILD_AWS_TESTS") == "1";

    public async Task InitializeAsync()
    {
        if (!Enabled)
        {
            return;
        }

        using var sns = new AmazonSimpleNotificationServiceClient();
        using var sqs = new AmazonSQSClient();
        var topic = await sns.FindTopicAsync("homebuild-events") ?? throw new InvalidOperationException("HomeBuild-Messaging is not deployed.");
        var markers = new Dictionary<string, string>();
        foreach (var type in Types)
        {
            var marker = Guid.NewGuid().ToString();
            markers[marker] = type;
            await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topic.TopicArn,
                Message = $$"""{"marker":"{{marker}}"}""",
                MessageAttributes = new() { ["type"] = new() { DataType = "String", StringValue = type } },
            });
        }

        foreach (var queue in Queues)
        {
            var url = (await sqs.GetQueueUrlAsync(queue)).QueueUrl;
            await Drain(sqs, queue, url, markers);
        }
    }

    // Reads the queue for 10 s. Our messages are deleted and recorded; anything else is hidden until the end and then released,
    // so it is received once by this fixture.
    private async Task Drain(AmazonSQSClient sqs, string queue, string url, Dictionary<string, string> markers)
    {
        var others = new List<string>();
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                var response = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, VisibilityTimeout = 60 });
                foreach (var message in response.Messages ?? [])
                {
                    var marker = markers.Keys.FirstOrDefault(m => message.Body.Contains(m, StringComparison.Ordinal));
                    if (marker is null)
                    {
                        others.Add(message.ReceiptHandle);
                        continue;
                    }

                    received[markers[marker]].Add(queue);
                    await sqs.DeleteMessageAsync(url, message.ReceiptHandle);
                }
            }
        }
        finally
        {
            foreach (var handle in others)
            {
                await sqs.ChangeMessageVisibilityAsync(url, handle, 0);
            }
        }
    }
}
