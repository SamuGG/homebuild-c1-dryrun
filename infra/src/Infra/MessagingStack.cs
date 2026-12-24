using Amazon.CDK;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.S3;
using Amazon.CDK.AWS.SNS;
using Amazon.CDK.AWS.SNS.Subscriptions;
using Amazon.CDK.AWS.SQS;

using Constructs;

namespace Infra;

#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class MessagingStack : Stack
#pragma warning restore CA1711
{
    /// <summary>Every CfnOutput value, for other stacks (Compute) to reference.</summary>
    public Dictionary<string, string> Outputs { get; } = [];

    public Topic Events { get; }
    public Queue Contracts { get; }
    public Queue Payments { get; }
    public Queue Notifications { get; }
    public Queue Extras { get; }
    public Role ApiRole { get; }

    /// <summary>Every queue's dead-letter queue, for the alarm (OperationsStack).</summary>
    public IReadOnlyList<IQueue> DeadLetterQueues => [.. new[] { Contracts, Payments, Notifications, Extras }.Select(q => q.DeadLetterQueue!.Queue)];

    private readonly HomeBuildEnvironment environment;

    public MessagingStack(Construct scope, string id, IStackProps props, string filesBucketName, HomeBuildEnvironment environment)
        : base(scope, id, props)
    {
        this.environment = environment;
        // cdk-nag SNS3: publishers must use TLS.
        Events = new Topic(this, "Events", new TopicProps { TopicName = environment.ResourceName("events"), EnforceSSL = true });

        // Visibility timeout: above the worst-case processing time, or two consumers work on one message.
        // Retention: 4 days (the default) gives a long weekend to fix a stopped consumer.
        Contracts = QueueWithDlq("contracts", Duration.Seconds(120)); // PDF generation and an S3 write
        Payments = QueueWithDlq("payments", Duration.Seconds(30));    // one small transaction
        Notifications = QueueWithDlq("notifications", Duration.Seconds(180)); // Six times the Lambda's timeout
        Extras = QueueWithDlq("extras", Duration.Seconds(30)); // one small transaction per event
        Subscribe(Extras, "MilestoneCompleted");

        Subscribe(Contracts, "DepositPaid");
        Subscribe(Payments, "MilestoneCompleted");
        Subscribe(Notifications, "MilestoneCompleted", "ContractIssued", "ReservationExpired", "ExtrasUnlocked", "ExtrasPaid", "SnagAcknowledgementOverdue", "SnagVisitTomorrow"); // ExtrasPaid; Lab 5: snag reminders

        var files = Bucket.FromBucketName(this, "Files", filesBucketName);

        // The API publishes events and consumes its own module's queues. Nothing else.
        ApiRole = new Role(this, "ApiRole", new RoleProps
        {
            RoleName = environment.ResourceName("api-messaging"),
            AssumedBy = new AccountRootPrincipal(),
            MaxSessionDuration = Duration.Hours(1),
        });
        Events.GrantPublish(ApiRole);
        Payments.GrantConsumeMessages(ApiRole);
        Extras.GrantConsumeMessages(ApiRole); // After ApiRole exists (the doc's placement fails with CS8604)

        // The contract worker consumes one queue, reads its DLQ's depth and writes contracts.
        var contractsWorker = new Role(this, "ContractsWorkerRole", new RoleProps
        {
            RoleName = environment.ResourceName("worker-contracts"),
            AssumedBy = new AccountRootPrincipal(),
            MaxSessionDuration = Duration.Hours(1),
        });
        Contracts.GrantConsumeMessages(contractsWorker);
        Contracts.DeadLetterQueue!.Queue.Grant(contractsWorker, "sqs:GetQueueAttributes");
        contractsWorker.AddToPolicy(Guardrails.Allow(["s3:PutObject"], files.ArnForObjects("contracts/*"))); // Not GrantPut's s3:Abort*
        Events.GrantPublish(contractsWorker); // ContractIssued, through the worker's own outbox

        Guardrails.AcknowledgeAll(ApiRole, "Object keys under notifications/* and schedule names in this environment's group are "
            + "made at run time, so the resource needs a trailing wildcard.",
            Guardrails.FilesObjects(environment, "notifications/*"),
            $"IAM5[Resource::arn:aws:scheduler:eu-west-2:{(Token.IsUnresolved(Account) ? "<AWS::AccountId>" : Account)}:schedule/{environment.Prefix}/*]");
        Guardrails.AcknowledgeAll(contractsWorker, "Contract PDFs get run-time keys under contracts/*.",
            Guardrails.FilesObjects(environment, "contracts/*"));

        _ = new CfnOutput(this, "TopicArn", new CfnOutputProps { Value = Events.TopicArn });
        Outputs["TopicArn"] = Events.TopicArn;
        _ = new CfnOutput(this, "ApiRoleArn", new CfnOutputProps { Value = ApiRole.RoleArn });
        Outputs["ApiRoleArn"] = ApiRole.RoleArn;
        _ = new CfnOutput(this, "ContractsWorkerRoleArn", new CfnOutputProps { Value = contractsWorker.RoleArn });
        Outputs["ContractsWorkerRoleArn"] = contractsWorker.RoleArn;
        // The queue URLs the AppHost passes to the API and workers (they came from user-secrets before).
        _ = new CfnOutput(this, "PaymentsQueueUrl", new CfnOutputProps { Value = Payments.QueueUrl });
        Outputs["PaymentsQueueUrl"] = Payments.QueueUrl;
        _ = new CfnOutput(this, "ExtrasQueueUrl", new CfnOutputProps { Value = Extras.QueueUrl });
        Outputs["ExtrasQueueUrl"] = Extras.QueueUrl;
        _ = new CfnOutput(this, "ContractsQueueUrl", new CfnOutputProps { Value = Contracts.QueueUrl });
        Outputs["ContractsQueueUrl"] = Contracts.QueueUrl;
    }

    private Queue QueueWithDlq(string name, Duration visibilityTimeout)
    {
        var dlq = new Queue(this, $"{name}-dlq", new QueueProps
        {
            QueueName = environment.ResourceName($"{name}-dlq"),
            RetentionPeriod = Duration.Days(14), // the maximum: a parked message waits for a person
            Encryption = QueueEncryption.SQS_MANAGED,
            EnforceSSL = true,
        });
        return new Queue(this, name, new QueueProps
        {
            QueueName = environment.ResourceName(name),
            VisibilityTimeout = visibilityTimeout,
            Encryption = QueueEncryption.SQS_MANAGED,
            EnforceSSL = true,
            DeadLetterQueue = new DeadLetterQueue { Queue = dlq, MaxReceiveCount = 5 },
        });
    }

    private void Subscribe(Queue queue, params string[] types) =>
        // CDK also adds the queue policy that lets only this topic send to the queue.
        Events.AddSubscription(new SqsSubscription(queue, new SqsSubscriptionProps
        {
            RawMessageDelivery = true,
            FilterPolicy = new Dictionary<string, SubscriptionFilter>
            {
                ["type"] = SubscriptionFilter.StringFilter(new StringConditions { Allowlist = types }),
            },
        }));
}