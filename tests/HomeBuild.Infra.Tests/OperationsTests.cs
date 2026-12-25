using System.Text.Json.Nodes;

using Infra;

namespace HomeBuild.Infra.Tests;

/// <summary>The two alarms that email a person, and what must never be in their templates.</summary>
public class OperationsTests
{
    private static SynthesisedStack Stack(string part) =>
        Synthesis.Of(HomeBuildEnvironment.Staging).Single(s => s.Name == $"HomeBuild-staging-{part}");

    private static List<JsonObject> Resources(string stack, string type) =>
        [.. Stack(stack).Resources.Select(r => r.Value!).Where(r => r["Type"]!.GetValue<string>() == type).Select(r => r["Properties"]!.AsObject())];

    private static JsonObject Alarm(string stack, string name) =>
        Resources(stack, "AWS::CloudWatch::Alarm").Single(a => a["AlarmName"]!.GetValue<string>() == $"homebuild-staging-{name}");

    private static string Expression(JsonObject alarm) =>
        alarm["Metrics"]!.AsArray().Select(m => m!["Expression"]?.GetValue<string>()).Single(e => e is not null)!;

    private static List<string> MetricNames(JsonObject alarm) =>
        [.. alarm["Metrics"]!.AsArray().Select(m => m!["MetricStat"]?["Metric"]!["MetricName"]!.GetValue<string>()).OfType<string>()];

    [Test]
    [Arguments("Compute", "api-5xx-rate", "api-errors.md")]
    [Arguments("Operations", "dead-letters", "dead-letters.md")]
    [Arguments("Operations", "late-messages", "late-messages.md")]
    public async Task Alarm_emails_when_it_fires_and_when_it_clears_and_names_its_runbook(string stack, string name, string runbook)
    {
        var alarm = Alarm(stack, name);
        using (Assert.Multiple())
        {
            await Assert.That(alarm["AlarmActions"]!.AsArray().Count).IsEqualTo(1);
            await Assert.That(alarm["OKActions"]!.ToJsonString()).IsEqualTo(alarm["AlarmActions"]!.ToJsonString());
            await Assert.That(alarm["AlarmDescription"]!.GetValue<string>()).EndsWith($"/docs/runbooks/{runbook}");
            await Assert.That(alarm["TreatMissingData"]!.GetValue<string>()).IsEqualTo("notBreaching");
        }
    }

    [Test]
    public async Task Error_rate_counts_the_load_balancers_own_errors_in_both_halves()
    {
        var alarm = Alarm("Compute", "api-5xx-rate");
        var halves = Expression(alarm).Split(" / ");

        await Assert.That(MetricNames(alarm)).IsEquivalentTo(["HTTPCode_Target_5XX_Count", "HTTPCode_ELB_5XX_Count", "RequestCount"]);
        await Assert.That(halves[0]).Contains("FILL(errors, 0) + FILL(own, 0)");
        await Assert.That(halves[1]).Contains("FILL(requests, 0) + FILL(own, 0)");
    }

    [Test]
    public async Task Latency_alarm_rolls_back_but_emails_nobody() =>
        await Assert.That(Alarm("Compute", "api-p99-latency").ContainsKey("AlarmActions")).IsFalse();

    [Test]
    public async Task Dead_letter_alarm_covers_every_dead_letter_queue()
    {
        var queues = Resources("Messaging", "AWS::SQS::Queue").Concat(Resources("Scheduling", "AWS::SQS::Queue"))
            .Count(q => q["QueueName"]!.GetValue<string>().EndsWith("-dlq", StringComparison.Ordinal));
        var alarm = Alarm("Operations", "dead-letters");

        await Assert.That(queues).IsEqualTo(5);
        await Assert.That(MetricNames(alarm).Count).IsEqualTo(queues);
        await Assert.That(Expression(alarm).Split("FILL(").Length - 1).IsEqualTo(queues);
    }

    [Test]
    public async Task Late_messages_alarm_fires_long_before_a_message_gives_up()
    {
        var alarm = Alarm("Operations", "late-messages");

        await Assert.That(MetricNames(alarm).Distinct()).IsEquivalentTo(["ApproximateAgeOfOldestMessage"]);
        // The queues with our own consumer; Lambda reads the notifications queue.
        foreach (var queue in new List<string> { "contracts", "payments", "extras", "scheduled" })
        {
            await Assert.That(alarm["Metrics"]!.ToJsonString()).Contains($"\"homebuild-staging-{queue}\"");
        }

        await Assert.That(alarm["Threshold"]!.GetValue<double>()).IsLessThan(310); // when a message reaches the dead-letter queue
    }

    [Test]
    public async Task Late_outbox_alarm_emails_and_reads_its_own_environment_only()
    {
        var alarm = Alarm("Operations", "late-outbox");
        var query = alarm["EvaluationCriteria"]!["PromQLCriteria"]!["Query"]!.GetValue<string>();

        await Assert.That(query).Contains("homebuild.outbox.oldest_unpublished.age");
        await Assert.That(query).Contains("\"@resource.deployment.environment.name\"=\"staging\"");
        await Assert.That(alarm["AlarmActions"]!.ToJsonString()).Contains("Alerts");
        await Assert.That(alarm["OKActions"]!.ToJsonString()).IsEqualTo(alarm["AlarmActions"]!.ToJsonString());
        await Assert.That(alarm["AlarmDescription"]!.GetValue<string>()).EndsWith("/docs/runbooks/late-messages.md");
    }

    [Test]
    public async Task Email_address_is_a_parameter_and_alarms_may_publish()
    {
        var subscription = Resources("Operations", "AWS::SNS::Subscription").Single();
        var statements = Resources("Operations", "AWS::SNS::TopicPolicy").Single()["PolicyDocument"]!["Statement"]!.AsArray();

        await Assert.That(subscription["Protocol"]!.GetValue<string>()).IsEqualTo("email");
        await Assert.That(subscription["Endpoint"]!.ToJsonString()).IsEqualTo("""{"Ref":"AlertEmail"}""");
        // The topic's own policy replaces the default one, so without this statement the alarm fires and no email comes.
        await Assert.That(statements.Any(s => s!["Effect"]!.GetValue<string>() == "Allow"
            && s["Principal"]!.ToJsonString().Contains("cloudwatch.amazonaws.com", StringComparison.Ordinal))).IsTrue();
    }
}