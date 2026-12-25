using Amazon.CDK;
using Amazon.CDK.AWS.CloudWatch;
using Amazon.CDK.AWS.CloudWatch.Actions;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.SNS;
using Amazon.CDK.AWS.SNS.Subscriptions;
using Amazon.CDK.AWS.SQS;

using Constructs;

namespace Infra;

/// <summary>
/// What may email a person (ADR-0020): the topic, its one subscriber, and the alarms on messages. The API's error-rate alarm is
/// in Compute, where its load balancer and the blue/green rollback are, and sends here too. Deployed by hand with a new
/// environment, before Compute, which names the topic.
/// </summary>
#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class OperationsStack : Stack
#pragma warning restore CA1711
{
    // The queues our own consumers retry. Lambda retries the notifications queue by its visibility timeout instead.
    private static readonly string[] retriedQueues = ["contracts", "payments", "extras"];

    public Topic Alerts { get; }

    public OperationsStack(Construct scope, string id, IStackProps props, HomeBuildEnvironment environment, IReadOnlyList<IQueue> deadLetterQueues)
        : base(scope, id, props)
    {
        ArgumentNullException.ThrowIfNull(environment);

        // A parameter, given on the command line: an address in code, context or an environment variable read at synthesis would
        // end up in git, in the template or in a public job log. NoEcho hides it from the console and describe-stacks.
        var email = new CfnParameter(this, "AlertEmail", new CfnParameterProps
        {
            Type = "String",
            NoEcho = true,
            Description = "Who gets the alarm emails. They confirm the subscription from their inbox.",
            AllowedPattern = @"[^@\s]+@[^@\s]+\.[^@\s]+",
            ConstraintDescription = "must be an email address",
        });

        Alerts = new Topic(this, "Alerts", new TopicProps { TopicName = environment.ResourceName("alerts"), EnforceSSL = true });
        // EnforceSSL gives the topic a policy of its own, which replaces the default that lets the account's alarms publish.
        Alerts.AddToResourcePolicy(new PolicyStatement(new PolicyStatementProps
        {
            Sid = "AlarmsOfThisAccount",
            Principals = [new ServicePrincipal("cloudwatch.amazonaws.com")],
            Actions = ["sns:Publish"],
            Resources = [Alerts.TopicArn],
            Conditions = new Dictionary<string, object>
            {
                ["StringEquals"] = new Dictionary<string, object> { ["aws:SourceAccount"] = Account },
            },
        }));
        Alerts.AddSubscription(new EmailSubscription(email.ValueAsString));

        var minute = Duration.Minutes(1);
        var depths = deadLetterQueues.Select((queue, i) => (Id: $"q{i}", Metric: (IMetric)queue.MetricApproximateNumberOfMessagesVisible(
            new MetricOptions { Period = minute, Statistic = "Maximum" }))).ToDictionary(d => d.Id, d => d.Metric);
        var deadLetters = new Alarm(this, "DeadLettersAlarm", new AlarmProps
        {
            AlarmName = environment.ResourceName("dead-letters"),
            AlarmDescription = "A message gave up after five attempts: a buyer is waiting for something that will never happen. "
                + Runbook("dead-letters.md"),
            Metric = new MathExpression(new MathExpressionProps
            {
                // SQS stops reporting a queue nobody has used for hours: that queue counts as empty, not as unknown.
                Expression = string.Join(" + ", depths.Keys.Select(id => $"FILL({id}, 0)")),
                Label = "Messages in dead-letter queues",
                UsingMetrics = depths,
                Period = minute,
            }),
            Threshold = 0,
            EvaluationPeriods = 1,
            ComparisonOperator = ComparisonOperator.GREATER_THAN_THRESHOLD,
            TreatMissingData = TreatMissingData.NOT_BREACHING,
        });
        Notify(deadLetters, Alerts);

        // A failing message waits 10, 20, 40, 80 and 160 s between its attempts, so it takes over five minutes to give up. Past
        // 90 s it has failed about four times: buyers are waiting, and nothing has been given up yet.
        var ages = retriedQueues.ToDictionary(q => q, q => (IMetric)new Metric(new MetricProps
        {
            Namespace = "AWS/SQS",
            MetricName = "ApproximateAgeOfOldestMessage",
            DimensionsMap = new Dictionary<string, string> { ["QueueName"] = environment.ResourceName(q) },
            Statistic = "Maximum",
            Period = minute,
        }));
        Notify(new Alarm(this, "LateMessagesAlarm", new AlarmProps
        {
            AlarmName = environment.ResourceName("late-messages"),
            AlarmDescription = "A message has waited over 90 seconds: something it needs is failing, and buyers are waiting. "
                + Runbook("late-messages.md"),
            Metric = new MathExpression(new MathExpressionProps
            {
                Expression = $"MAX([{string.Join(", ", ages.Keys.Select(q => $"FILL({q}, 0)"))}])",
                Label = "Oldest message (seconds)",
                UsingMetrics = ages,
                Period = minute,
            }),
            Threshold = 90,
            EvaluationPeriods = 1,
            ComparisonOperator = ComparisonOperator.GREATER_THAN_THRESHOLD,
            TreatMissingData = TreatMissingData.NOT_BREACHING,
        }), Alerts);

        // Before the queue: when nothing can be published, no queue and no request shows it. The metric comes over OpenTelemetry,
        // which only PromQL reads.
        Notify(new PromQLAlarm(this, "LateOutboxAlarm", new PromQLAlarmProps
        {
            AlarmName = environment.ResourceName("late-outbox"),
            AlarmDescription = "An event has waited over a minute to be published: what buyers do has no effect. "
                + Runbook("late-messages.md"),
            Query = "max by (\"homebuild.module\") ({\"homebuild.outbox.oldest_unpublished.age\", "
                + $"\"@resource.deployment.environment.name\"=\"{environment.Name}\"}}) > 60",
            EvaluationInterval = minute,
            PendingPeriod = minute,
            RecoveryPeriod = minute,
        }), Alerts);
    }

    /// <summary>One email when it fires and one when it clears.</summary>
    public static void Notify(AlarmBase alarm, ITopic alerts)
    {
        ArgumentNullException.ThrowIfNull(alarm);
        var action = new SnsAction(alerts);
        alarm.AddAlarmAction(action);
        alarm.AddOkAction(action);
    }

    public static string Runbook(string file) => $"Runbook: https://github.com/SamuGG/homebuild-c1-dryrun/blob/main/docs/runbooks/{file}";
}