using System.Text.Json.Nodes;

using Infra;

namespace HomeBuild.Infra.Tests;

/// <summary>Staging's containers on ECS, checked on the synthesised templates.</summary>
public class ComputeTests
{
    private static IEnumerable<JsonObject> Compute(string type) =>
        Synthesis.Of(HomeBuildEnvironment.Staging)
            .Where(s => s.Name is "HomeBuild-staging-Compute" or "HomeBuild-staging-Migrations")
            .SelectMany(s => s.Resources.Select(r => r.Value!))
            .Where(r => r["Type"]!.GetValue<string>() == type)
            .Select(r => r["Properties"]!.AsObject());

    private static JsonObject Service(string name) =>
        Compute("AWS::ECS::Service").Single(s => s["ServiceName"]!.GetValue<string>() == $"homebuild-staging-{name}");

    [Test]
    public async Task The_web_app_is_an_Express_Mode_service_checked_on_ready()
    {
        var web = Compute("AWS::ECS::ExpressGatewayService").Single();

        await Assert.That(web["HealthCheckPath"]!.GetValue<string>()).IsEqualTo("/ready");
        // Express Mode runs x86_64 by default and CloudFormation can't set it: our own task definition must be used.
        await Assert.That(web.ContainsKey("TaskDefinitionArn")).IsTrue();
    }

    [Test]
    public async Task The_API_deploys_blue_green_with_a_bake_time_alarms_and_a_release_check()
    {
        var deployment = Service("api")["DeploymentConfiguration"]!;
        var alarms = deployment["Alarms"]!;
        var hook = deployment["LifecycleHooks"]![0]!;

        await Assert.That(deployment["Strategy"]!.GetValue<string>()).IsEqualTo("BLUE_GREEN");
        await Assert.That(deployment["BakeTimeInMinutes"]!.GetValue<int>()).IsGreaterThan(0);
        await Assert.That(alarms["Enable"]!.GetValue<bool>()).IsTrue();
        await Assert.That(alarms["Rollback"]!.GetValue<bool>()).IsTrue();
        await Assert.That(alarms["AlarmNames"]!.AsArray().Count).IsEqualTo(2); // 5xx rate and p99 latency
        await Assert.That(hook["LifecycleStages"]![0]!.GetValue<string>()).IsEqualTo("POST_TEST_TRAFFIC_SHIFT");
        // Both listeners (production and test) are moved by ECS between the blue and green target groups.
        var target = Service("api")["LoadBalancers"]![0]!["AdvancedConfiguration"]!;
        await Assert.That(target.AsObject().ContainsKey("ProductionListenerRule")).IsTrue();
        await Assert.That(target.AsObject().ContainsKey("TestListenerRule")).IsTrue();
    }

    [Test]
    public async Task The_API_load_balancer_is_internal_and_reached_through_CloudFront_over_HTTPS()
    {
        var loadBalancer = Compute("AWS::ElasticLoadBalancingV2::LoadBalancer").Single();
        var behaviour = Compute("AWS::CloudFront::Distribution").Single()["DistributionConfig"]!["DefaultCacheBehavior"]!;

        await Assert.That(loadBalancer["Scheme"]!.GetValue<string>()).IsEqualTo("internal");
        await Assert.That(behaviour["ViewerProtocolPolicy"]!.GetValue<string>()).IsEqualTo("https-only");
        await Assert.That(Compute("AWS::CloudFront::VpcOrigin").Count()).IsEqualTo(1);
    }

    [Test]
    public async Task Every_task_runs_on_ARM64()
    {
        var tasks = Compute("AWS::ECS::TaskDefinition").ToList();

        await Assert.That(tasks.Count).IsEqualTo(4); // migrations, api, web, workers
        foreach (var task in tasks)
        {
            await Assert.That(task["RuntimePlatform"]!["CpuArchitecture"]!.GetValue<string>()).IsEqualTo("ARM64");
        }
    }

    [Test]
    public async Task The_workers_roll_out_with_the_circuit_breaker_and_rollback()
    {
        var workers = Service("workers");
        var breaker = workers["DeploymentConfiguration"]!["DeploymentCircuitBreaker"]!;

        await Assert.That(workers["DesiredCount"]!.GetValue<int>()).IsEqualTo(1);
        await Assert.That(breaker["Enable"]!.GetValue<bool>()).IsTrue();
        await Assert.That(breaker["Rollback"]!.GetValue<bool>()).IsTrue();
    }

    [Test]
    public async Task Deployed_apps_run_as_Staging_and_get_secrets_from_Secrets_Manager_only()
    {
        foreach (var task in Compute("AWS::ECS::TaskDefinition").Where(t => t["Family"]!.ToJsonString() != "\"homebuild-staging-migrations\""))
        {
            var container = task["ContainerDefinitions"]![0]!;
            var environment = container["Environment"]!.AsArray().Select(e => e!["Name"]!.GetValue<string>()).ToList();
            var secrets = container["Secrets"]!.AsArray().Select(s => s!["Name"]!.GetValue<string>()).ToList();

            await Assert.That(environment).Contains("ASPNETCORE_ENVIRONMENT");
            await Assert.That(environment).DoesNotContain("Database__Password");
            await Assert.That(secrets).Contains("Database__Password");
        }
    }
}