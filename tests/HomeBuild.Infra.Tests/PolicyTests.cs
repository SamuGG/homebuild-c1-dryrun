using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Infra;

namespace HomeBuild.Infra.Tests;

/// <summary>
/// No IAM statement in any dev or staging template may use <c>*</c> in an action, or in a resource that
/// isn't on this written allow list. Each entry says which actions may use it and why.
/// </summary>
public partial class PolicyTests
{
    private sealed record Allowed(Regex Resource, string[] Actions, string Reason);

    private static readonly Allowed[] AllowList =
    [
        new(Exact("*"), ["ecr:GetAuthorizationToken"], "ECR's registry token has no resource-level permissions"),
        new(Exact("*"), ["access-analyzer:ValidatePolicy"], "Access Analyzer validation has no resource-level permissions"),
        new(Exact("*"), ["xray:PutTraceSegments", "cloudwatch:PutMetricData"], "C14: the CloudWatch agent sends traces and metrics; neither has resource-level permissions"),
        new(Suffix("/incoming/*"), ["s3:PutObject", "s3:GetObject", "s3:DeleteObject"], "Uploads: the upload role's own prefix"),
        new(Suffix("/floor-plans/*"), ["s3:PutObject"], "Floor plans, written under their own prefix"),
        new(Suffix("/diary/*"), ["s3:PutObject"], "Site diary photos"),
        new(Suffix("/snags/*"), ["s3:PutObject", "s3:GetObject"], "Snag photos"),
        new(Suffix("/contracts/*"), ["s3:PutObject"], "The contracts worker's documents"),
        new(Suffix(":log-stream:*"), ["logs:CreateLogStream", "logs:PutLogEvents"], "A Lambda's streams in its own log group"),
        new(Suffix("/notifications/*"), ["s3:PutObject", "s3:GetObject"], "Notifications written by the Lambda, read by the API"),
        new(new(@"parameter/homebuild/[a-z]+/\*$"), ["ssm:GetParametersByPath"], "Each app reads its environment's settings by path"),
        new(new(@"parameter/homebuild/[a-z]+/data-protection/[a-z]+\*$"), ["ssm:PutParameter"], "Each app's key ring, named by the library"),
        new(new(@"repository/homebuild-(staging|production)-\*$"), ["ecr:BatchCheckLayerAvailability", "ecr:InitiateLayerUpload", "ecr:UploadLayerPart", "ecr:CompleteLayerUpload", "ecr:PutImage", "ecr:BatchGetImage", "ecr:DescribeImages", "ecr:GetDownloadUrlForLayer", "ecr:DescribeImageScanFindings"], "C13: a deploy role pushes and verifies its environment's images; production also reads staging's to verify and promote them"),
        new(new(@"task-definition/homebuild-(staging|production)-migrations:\*$"), ["ecs:RunTask"], "C13: every revision of the migration task, in its cluster only"),
        new(new(@"task/homebuild-(staging|production)-migrations/\*$"), ["ecs:DescribeTasks"], "C13: migration task IDs are generated at run time"),
        new(new(@"log-group:/ecs/homebuild-(staging|production)-migrate:\*$"), ["logs:FilterLogEvents"], "C13: the migration task's log streams"),
        new(new(@"stack/HomeBuild-(staging|production)-\*/\*$"), ["cloudformation:DescribeStacks"], "C13: the environment's stack outputs"),
        new(new(@"schedule/homebuild(-[a-z]+)?/\*$"), ["scheduler:CreateSchedule", "scheduler:DeleteSchedule", "scheduler:GetSchedule"], "C11: one-off schedules in the environment's group"),
    ];

    /// <summary>AWS-managed policies attached to roles: their wildcards aren't in the template, so each is listed here.</summary>
    private static readonly Dictionary<string, string> ManagedPolicies = new()
    {
        ["service-role/AWSLambdaBasicExecutionRole"] = "CDK's own AwsCustomResource and auto-delete Lambdas, which run only during deploys",
        ["service-role/AmazonECSInfrastructureRoleforExpressGatewayServices"] = "ECS Express Mode's infrastructure role",
        ["service-role/AWSLambdaVPCAccessExecutionRole"] = "C13: the API release check, a Lambda in the VPC (its network interfaces)",
        ["AmazonECSInfrastructureRolePolicyForLoadBalancers"] = "C13: ECS blue/green moving the API's listener rules",
    };

    [Test]
    [MethodDataSource(nameof(Environments))]
    public async Task Every_attached_managed_policy_is_on_the_allow_list(HomeBuildEnvironment environment)
    {
        var unlisted = Synthesis.Of(environment).SelectMany(stack => stack.Resources
                .Where(r => r.Value!["Type"]!.GetValue<string>() == "AWS::IAM::Role")
                .SelectMany(r => Strings(r.Value!["Properties"]?["ManagedPolicyArns"])
                    .Where(arn => !ManagedPolicies.Keys.Any(arn.EndsWith))
                    .Select(arn => $"{stack.Name}/{r.Key}: {arn}")))
            .ToList();

        await Assert.That(unlisted).IsEmpty();
    }

    private static Regex Exact(string value) => new($"^{Regex.Escape(value)}$");

    private static Regex Suffix(string value) => new($"{Regex.Escape(value)}$");

    public static IEnumerable<Func<HomeBuildEnvironment>> Environments() => [() => HomeBuildEnvironment.Dev, () => HomeBuildEnvironment.Staging, () => HomeBuildEnvironment.Production];

    [Test]
    [MethodDataSource(nameof(Environments))]
    public async Task No_action_has_a_wildcard(HomeBuildEnvironment environment)
    {
        var wildcards = Statements(environment)
            .SelectMany(s => s.Actions.Where(a => a.Contains('*')).Select(a => $"{s.Where}: {a}"))
            .ToList();

        await Assert.That(wildcards).IsEmpty();
    }

    [Test]
    [MethodDataSource(nameof(Environments))]
    public async Task Every_wildcard_resource_is_on_the_allow_list(HomeBuildEnvironment environment)
    {
        var unlisted = Statements(environment)
            .SelectMany(s => s.Resources.Where(r => r.Contains('*'))
                .Where(r => !AllowList.Any(a => a.Resource.IsMatch(r) && s.Actions.All(a.Actions.Contains)))
                .Select(r => $"{s.Where}: [{string.Join(", ", s.Actions)}] on {r}"))
            .ToList();

        await Assert.That(unlisted).IsEmpty();
    }

    [Test]
    public async Task The_test_catches_a_wildcard_that_is_not_listed()
    {
        // The Break's sqs:* on *: both rules must reject it.
        string[] actions = ["sqs:*"];
        var listed = AllowList.Any(a => a.Resource.IsMatch("*") && actions.All(a.Actions.Contains));

        await Assert.That(listed).IsFalse();
        await Assert.That(actions.Any(a => a.Contains('*'))).IsTrue();
    }

    private sealed record Statement(string Where, string[] Actions, string[] Resources);

    private static IEnumerable<Statement> Statements(HomeBuildEnvironment environment) =>
        Synthesis.Of(environment).SelectMany(stack => stack.Resources.SelectMany(resource =>
            Documents(resource.Value!).SelectMany(document => AsArray(document["Statement"]))
                .Where(s => s!["Effect"]?.GetValue<string>() == "Allow")
                .Select(s => new Statement(
                    $"{stack.Name}/{resource.Key}",
                    Strings(s!["Action"]).ToArray(),
                    Strings(s["Resource"]).ToArray()))));

    private static IEnumerable<JsonNode> Documents(JsonNode resource)
    {
        var properties = resource["Properties"];
        switch (resource["Type"]!.GetValue<string>())
        {
            case "AWS::IAM::Policy" or "AWS::IAM::ManagedPolicy":
                yield return properties!["PolicyDocument"]!;
                break;
            case "AWS::IAM::Role":
                foreach (var policy in AsArray(properties?["Policies"]))
                {
                    yield return policy!["PolicyDocument"]!;
                }
                break;
        }
    }

    private static IEnumerable<JsonNode?> AsArray(JsonNode? node)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                yield return item;
            }
        }
        else if (node is not null)
        {
            yield return node;
        }
    }

    /// <summary>Plain strings, and Fn::Join resolved with each token as &lt;token&gt;, so a resource's shape can be matched.</summary>
    private static IEnumerable<string> Strings(JsonNode? node) => AsArray(node).Select(n => n switch
    {
        JsonValue value => value.GetValue<string>(),
        JsonObject o when o["Fn::Sub"] is JsonValue sub => sub.GetValue<string>(),
        JsonObject o when o["Fn::Join"] is JsonArray join =>
            string.Join(join[0]!.GetValue<string>(), join[1]!.AsArray().Select(part => part is JsonValue v ? v.GetValue<string>() : "<token>")),
        _ => "<token>",
    });
}