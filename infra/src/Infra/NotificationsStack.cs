using Amazon.CDK;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.Lambda;
using Amazon.CDK.AWS.Lambda.EventSources;
using Amazon.CDK.AWS.Logs;
using Amazon.CDK.AWS.S3;
using Amazon.CDK.AWS.SQS;

using Constructs;

namespace Infra;

#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class NotificationsStack : Stack
#pragma warning restore CA1711
{
    public NotificationsStack(Construct scope, string id, IStackProps props, IQueue queue, IRole apiRole, string filesBucketName,
        string lambdaZipPath, HomeBuildEnvironment environment)
        : base(scope, id, props)
    {
        var files = Bucket.FromBucketName(this, "Files", filesBucketName);

        // Created here, not by Lambda, so it has a retention and goes with cdk destroy.
        var logs = new LogGroup(this, "Logs", new LogGroupProps
        {
            LogGroupName = $"/aws/lambda/{environment.ResourceName("notifications")}",
            Retention = RetentionDays.ONE_WEEK,
            RemovalPolicy = RemovalPolicy.DESTROY,
        });

        var function = new Function(this, "Function", new FunctionProps
        {
            FunctionName = environment.ResourceName("notifications"),
            Runtime = Runtime.PROVIDED_AL2023,
            Architecture = Architecture.ARM_64,
            Handler = "bootstrap",
            Code = Code.FromAsset(lambdaZipPath),
            MemorySize = 256,
            Timeout = Duration.Seconds(30), // the queue's visibility timeout is six times this (Lab 1)
            LogGroup = logs,
            Environment = new Dictionary<string, string> { ["BUCKET_NAME"] = filesBucketName },
        });

        // The mapping grants receive and delete on this queue only; the function writes notifications and nothing else.
        function.AddEventSource(new SqsEventSource(queue, new SqsEventSourceProps { BatchSize = 10, ReportBatchItemFailures = true }));
        files.GrantPut(function, "notifications/*");

        // The API reads a buyer's notifications for My Home.
        files.GrantRead(apiRole, "notifications/*");

        Guardrails.Acknowledge(function, "IAM4[Policy::arn:<AWS::Partition>:iam::aws:policy/service-role/AWSLambdaBasicExecutionRole]",
            "AWSLambdaBasicExecutionRole is CDK's default for writing the function's logs; "
            + "Lab 4 replaces it with a statement on this function's log group.");
        Guardrails.AcknowledgeAll(function, "Notification files get run-time keys under notifications/*; s3:Abort* comes from "
            + "CDK's GrantPut and is replaced with explicit actions in Lab 4.",
            Guardrails.FilesObjects(environment, "notifications/*"), "IAM5[Action::s3:Abort*]");
    }
}