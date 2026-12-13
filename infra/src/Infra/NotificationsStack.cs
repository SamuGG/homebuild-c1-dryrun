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

        // C12 Lab 4: its own role, writing only to its own log group (not AWSLambdaBasicExecutionRole's logs:* on *).
        var role = new Role(this, "FunctionRole", new RoleProps { AssumedBy = new ServicePrincipal("lambda.amazonaws.com") });
        role.AddToPolicy(Guardrails.Allow(["logs:CreateLogStream", "logs:PutLogEvents"], // LogGroupArn already ends in ":*", so build the stream ARN from the name.
            $"arn:{Aws.PARTITION}:logs:{Aws.REGION}:{Aws.ACCOUNT_ID}:log-group:{logs.LogGroupName}:log-stream:*"));
        var function = new Function(this, "Function", new FunctionProps
        {
            Role = role,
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
        // C12 Lab 4: by hand, because GrantPut adds s3:Abort* and the object-lock and tagging puts the function never uses.
        function.AddToRolePolicy(Guardrails.Allow(["s3:PutObject"], files.ArnForObjects("notifications/*")));

        // The API reads a buyer's notifications for My Home.
        // C12 Lab 4: GrantRead adds s3:GetObject*, s3:GetBucket* and s3:List*; the API only reads objects it names.
        apiRole.AddToPrincipalPolicy(Guardrails.Allow(["s3:GetObject"], files.ArnForObjects("notifications/*")));
        // S3NotificationReader lists a buyer's prefix (ListObjectsV2) before reading: the bucket, under notifications/ only.
        apiRole.AddToPrincipalPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["s3:ListBucket"],
            Resources = [files.BucketArn],
            Conditions = new Dictionary<string, object>
            {
                ["StringLike"] = new Dictionary<string, string> { ["s3:prefix"] = "notifications/*" },
            },
        }));

        Guardrails.AcknowledgeAll(role, "Notification files get run-time keys under notifications/*, and log streams are "
            + "named by Lambda at run time.",
            Guardrails.FilesObjects(environment, "notifications/*"), "IAM5[Resource::arn:<AWS::Partition>:logs:<AWS::Region>:<AWS::AccountId>:log-group:<Logs6819BB44>:log-stream:*]");
    }
}