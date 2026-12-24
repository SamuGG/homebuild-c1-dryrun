using System.Text.Json.Nodes;

using Infra;

namespace HomeBuild.Infra.Tests;

/// <summary>The rules every environment's templates keep, checked on the synthesised CloudFormation.</summary>
public class TemplateTests
{
    public static IEnumerable<Func<HomeBuildEnvironment>> Environments() =>
        [() => HomeBuildEnvironment.Dev, () => HomeBuildEnvironment.Staging, () => HomeBuildEnvironment.Production];

    [Test]
    [MethodDataSource(nameof(Environments))]
    public async Task Every_resource_has_project_and_env_tags(HomeBuildEnvironment environment)
    {
        // Every resource CloudFormation can tag; the rest (policies, permissions) can't carry a tag.
        var untagged = Synthesis.Of(environment)
            .SelectMany(stack => stack.TaggableIds
                .Where(id =>
                {
                    var tags = Tags(stack.Resources[id]!["Properties"]);
                    return tags.GetValueOrDefault("project") != "homebuild" || tags.GetValueOrDefault("env") != environment.Name;
                })
                .Select(id => $"{stack.Name}/{id}"))
            .ToList();

        await Assert.That(untagged).IsEmpty();
    }

    [Test]
    [MethodDataSource(nameof(Environments))]
    public async Task Every_log_group_has_retention(HomeBuildEnvironment environment)
    {
        var logGroups = Synthesis.Of(environment).SelectMany(stack => stack.Resources
            .Where(r => r.Value!["Type"]!.GetValue<string>() == "AWS::Logs::LogGroup")
            .Select(r => (Id: $"{stack.Name}/{r.Key}", Retention: r.Value!["Properties"]?["RetentionInDays"])))
            .ToList();

        await Assert.That(logGroups).IsNotEmpty();
        await Assert.That(logGroups.Where(g => g.Retention is null).Select(g => g.Id)).IsEmpty();
    }

    [Test]
    public async Task Dev_stack_names_are_unchanged()
    {
        var names = Synthesis.Of(HomeBuildEnvironment.Dev).Select(s => s.Name).ToList();

        // Renaming a deployed stack makes CloudFormation create a second copy; dev keeps its names.
        await Assert.That(names).IsEquivalentTo(
            ["HomeBuild-Identity", "HomeBuild-Storage-C5", "HomeBuild-Messaging", "HomeBuild-Scheduling", "HomeBuild-Notifications"]);
    }

    [Test]
    public async Task Staging_stack_names_carry_the_environment()
    {
        var names = Synthesis.Of(HomeBuildEnvironment.Staging).Select(s => s.Name).ToList();

        await Assert.That(names).IsEquivalentTo(
        [
            "HomeBuild-staging-Identity", "HomeBuild-staging-Storage", "HomeBuild-staging-Messaging",
            "HomeBuild-staging-Scheduling", "HomeBuild-staging-Notifications", "HomeBuild-staging-Network",
            "HomeBuild-staging-Data", "HomeBuild-staging-Registry", "HomeBuild-staging-Operations", "HomeBuild-staging-Compute",
            "HomeBuild-staging-Migrations",
            "HomeBuild-CI", // Account-wide CI identity, owned by the staging app
        ]);
    }

    [Test]
    public async Task No_two_environments_share_a_physical_name()
    {
        // Three environments in one account: a shared name (queue, role, topic, function) would make a later deploy fail.
        var dev = PhysicalNames(HomeBuildEnvironment.Dev);
        var staging = PhysicalNames(HomeBuildEnvironment.Staging);
        var production = PhysicalNames(HomeBuildEnvironment.Production);
        await Assert.That(dev.Intersect(staging)).IsEmpty();
        await Assert.That(dev.Intersect(production)).IsEmpty();
        await Assert.That(staging.Intersect(production)).IsEmpty();
    }

    [Test]
    public async Task A_NAT_gateway_fails_synthesis()
    {
        await Assert.That(Synthesis.WithNatGateway).Contains("NAT gateway: HomeBuild runs without one");
    }

    // Names unique in the account and Region. Others (Cognito group names, inline policy names) are scoped to their parent.
    private static readonly HashSet<string> AccountWideNames =
        ["TopicName", "QueueName", "RoleName", "FunctionName", "LogGroupName", "UserPoolName", "BucketName", "Name"];

    private static HashSet<string> PhysicalNames(HomeBuildEnvironment environment) => Synthesis.Of(environment)
        .SelectMany(s => s.Resources.Select(r => r.Value!["Properties"]))
        .OfType<JsonObject>()
        .SelectMany(p => p.Where(kv => AccountWideNames.Contains(kv.Key)))
        .Select(kv => kv.Value)
        .OfType<JsonValue>()
        .Select(v => v.ToString())
        .ToHashSet();

    // Most resources take a list of { Key, Value }; Cognito's user pool takes a map.
    private static Dictionary<string, string> Tags(JsonNode? properties)
    {
        var tags = properties?["Tags"] ?? properties?["UserPoolTags"];
        return tags switch
        {
            JsonArray list => list.ToDictionary(t => t!["Key"]!.GetValue<string>(), t => t!["Value"]!.GetValue<string>()),
            JsonObject map => map.ToDictionary(t => t.Key, t => t.Value!.GetValue<string>()),
            _ => [],
        };
    }
}