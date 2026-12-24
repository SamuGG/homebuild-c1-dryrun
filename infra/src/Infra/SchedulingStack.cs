using Amazon.CDK;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.Scheduler;
using Amazon.CDK.AWS.SQS;

using Constructs;

namespace Infra;

#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class SchedulingStack : Stack
#pragma warning restore CA1711
{
    /// <summary>Every CfnOutput value, for other stacks (Compute) to reference.</summary>
    public Dictionary<string, string> Outputs { get; } = [];

    public IQueue DeadLetterQueue { get; }

    public SchedulingStack(Construct scope, string id, IStackProps props, IRole apiRole, HomeBuildEnvironment environment)
        : base(scope, id, props)
    {
        var dlq = new Queue(this, "ScheduledDlq", new QueueProps
        {
            QueueName = environment.ResourceName("scheduled-dlq"),
            RetentionPeriod = Duration.Days(14),
            Encryption = QueueEncryption.SQS_MANAGED,
            EnforceSSL = true,
        });
        DeadLetterQueue = dlq;
        var queue = new Queue(this, "Scheduled", new QueueProps
        {
            QueueName = environment.ResourceName("scheduled"),
            VisibilityTimeout = Duration.Seconds(300), // reconciliation reads Stripe and every tenant
            Encryption = QueueEncryption.SQS_MANAGED,
            EnforceSSL = true,
            DeadLetterQueue = new DeadLetterQueue { Queue = dlq, MaxReceiveCount = 5 },
        });

        // Individual schedules can't be tagged; the group can, and the teardown finds schedules through it.
        var group = new CfnScheduleGroup(this, "Group", new CfnScheduleGroupProps
        {
            Name = environment.Prefix,
            Tags = [new CfnTag { Key = "project", Value = "homebuild" }, new CfnTag { Key = "lab", Value = "c09" }],
        });

        // EventBridge Scheduler assumes this role to deliver; it may send to one queue and nothing else.
        var schedulerRole = new Role(this, "SchedulerRole", new RoleProps
        {
            RoleName = environment.ResourceName("scheduler"),
            AssumedBy = new ServicePrincipal("scheduler.amazonaws.com"),
        });
        queue.GrantSendMessages(schedulerRole);

        // The API creates and deletes one-time schedules in its group, hands them the role above, and consumes the queue.
        apiRole.AddToPrincipalPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Sid = "ManageReservationSchedules",
            Actions = ["scheduler:CreateSchedule", "scheduler:DeleteSchedule", "scheduler:GetSchedule"],
            Resources = [Arn.Format(new ArnComponents { Service = "scheduler", Resource = "schedule", ResourceName = $"{environment.Prefix}/*" }, this)],
        }));
        apiRole.AddToPrincipalPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Sid = "PassOnlyTheSchedulerRole",
            Actions = ["iam:PassRole"],
            Resources = [schedulerRole.RoleArn],
        }));
        queue.GrantConsumeMessages(apiRole);

        Recurring(environment.ResourceName("reconcile-nightly"), "cron(30 2 * * ? *)", "ReconciliationDue");
        Recurring(environment.ResourceName("cleanup-hourly"), "cron(5 * * * ? *)", "CleanupDue");

        void Recurring(string name, string expression, string type)
        {
            var schedule = new CfnSchedule(this, name, new CfnScheduleProps
            {
                Name = name,
                GroupName = group.Name,
                ScheduleExpression = expression,
                ScheduleExpressionTimezone = "Europe/London",
                // Disabled outside CloudFormation; pinned here so no deploy (AppHost or cdk) turns them on.
                State = "DISABLED",
                FlexibleTimeWindow = new CfnSchedule.FlexibleTimeWindowProperty { Mode = "OFF" },
                Target = new CfnSchedule.TargetProperty
                {
                    Arn = queue.QueueArn,
                    RoleArn = schedulerRole.RoleArn,
                    Input = $$"""{"type":"{{type}}"}""",
                },
            });
            schedule.Node.AddDependency(group);
        }

        _ = new CfnOutput(this, "ScheduledQueueUrl", new CfnOutputProps { Value = queue.QueueUrl });
        Outputs["ScheduledQueueUrl"] = queue.QueueUrl;
        _ = new CfnOutput(this, "ScheduledQueueArn", new CfnOutputProps { Value = queue.QueueArn });
        Outputs["ScheduledQueueArn"] = queue.QueueArn;
        _ = new CfnOutput(this, "SchedulerRoleArn", new CfnOutputProps { Value = schedulerRole.RoleArn });
        Outputs["SchedulerRoleArn"] = schedulerRole.RoleArn;
    }
}