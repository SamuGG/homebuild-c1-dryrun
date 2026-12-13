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
    /// <summary>C12 Lab 3: every CfnOutput value, for other stacks (Compute) to reference.</summary>
    public Dictionary<string, string> Outputs { get; } = [];

    public Topic Events { get; }
    public Queue Contracts { get; }
    public Queue Payments { get; }
    public Queue Notifications { get; }
    public Queue Extras { get; }
    public Role ApiRole { get; }

    private readonly HomeBuildEnvironment environment;

    public MessagingStack(Construct scope, string id, IStackProps props, string filesBucketName, HomeBuildEnvironment environment)
        : base(scope, id, props)
    {
        this.environment = environment;
        // C12 Lab 1 (cdk-nag SNS3): publishers must use TLS.
        Events = new Topic(this, "Events", new TopicProps { TopicName = environment.ResourceName("events"), EnforceSSL = true });

        // Visibility timeout: above the worst-case processing time, or two consumers work on one message.
        // Retention: 4 days (the default) gives a long weekend to fix a stopped consumer.
        Contracts = QueueWithDlq("contracts", Duration.Seconds(120)); // PDF generation and an S3 write
        Payments = QueueWithDlq("payments", Duration.Seconds(30));    // one small transaction
        Notifications = QueueWithDlq("notifications", Duration.Seconds(180)); // Lab 6: six times the Lambda's timeout
        Extras = QueueWithDlq("extras", Duration.Seconds(30)); // one small transaction per event
        Subscribe(Extras, "MilestoneCompleted");

        Subscribe(Contracts, "DepositPaid");
        Subscribe(Payments, "MilestoneCompleted");
        Subscribe(Notifications, "MilestoneCompleted", "ContractIssued", "ReservationExpired", "ExtrasUnlocked", "ExtrasPaid", "SnagAcknowledgementOverdue", "SnagVisitTomorrow"); // C10 Lab 2: ExtrasPaid; Lab 5: snag reminders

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
        Extras.GrantConsumeMessages(ApiRole); // C10 Lab 1: after ApiRole exists (the doc's placement fails with CS8604)

        // The contract worker consumes one queue, reads its DLQ's depth (Lab 4) and writes contracts.
        var contractsWorker = new Role(this, "ContractsWorkerRole", new RoleProps
        {
            RoleName = environment.ResourceName("worker-contracts"),
            AssumedBy = new AccountRootPrincipal(),
            MaxSessionDuration = Duration.Hours(1),
        });
        Contracts.GrantConsumeMessages(contractsWorker);
        Contracts.DeadLetterQueue!.Queue.Grant(contractsWorker, "sqs:GetQueueAttributes");
        contractsWorker.AddToPolicy(Guardrails.Allow(["s3:PutObject"], files.ArnForObjects("contracts/*"))); // C12 Lab 4: not GrantPut's s3:Abort*
        Events.GrantPublish(contractsWorker); // ContractIssued, through the worker's own outbox

        Guardrails.AcknowledgeAll(ApiRole, "Object keys under notifications/* and schedule names in this environment's group are "
            + "made at run time, so the resource needs a trailing wildcard; the s3:GetObject*/GetBucket*/List* actions come from "
            + "CDK's GrantRead and are replaced with explicit actions in Lab 4.",
            Guardrails.FilesObjects(environment, "notifications/*"),
            $"IAM5[Resource::arn:aws:scheduler:eu-west-2:{(Token.IsUnresolved(Account) ? "<AWS::AccountId>" : Account)}:schedule/{environment.Prefix}/*]",
            "IAM5[Action::s3:GetBucket*]", "IAM5[Action::s3:GetObject*]", "IAM5[Action::s3:List*]");
        Guardrails.AcknowledgeAll(contractsWorker, "Contract PDFs get run-time keys under contracts/*; s3:Abort* comes from "
            + "CDK's GrantPut and is replaced with explicit actions in Lab 4.",
            Guardrails.FilesObjects(environment, "contracts/*"), "IAM5[Action::s3:Abort*]");

        _ = new CfnOutput(this, "TopicArn", new CfnOutputProps { Value = Events.TopicArn });
        Outputs["TopicArn"] = Events.TopicArn;
        _ = new CfnOutput(this, "ApiRoleArn", new CfnOutputProps { Value = ApiRole.RoleArn });
        Outputs["ApiRoleArn"] = ApiRole.RoleArn;
        _ = new CfnOutput(this, "ContractsWorkerRoleArn", new CfnOutputProps { Value = contractsWorker.RoleArn });
        Outputs["ContractsWorkerRoleArn"] = contractsWorker.RoleArn;
        // C11 Lab 4: the queue URLs the AppHost passes to the API and workers (they came from user-secrets before).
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