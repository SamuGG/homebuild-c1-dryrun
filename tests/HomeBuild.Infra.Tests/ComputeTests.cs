using System.Text.Json.Nodes;

using Infra;

namespace HomeBuild.Infra.Tests;

/// <summary>C12 Lab 3: staging's containers on ECS, checked on the synthesised templates.</summary>
public class ComputeTests
{
    private static IEnumerable<JsonObject> Compute(string type) =>
        Synthesis.Of(HomeBuildEnvironment.Staging)
            .Where(s => s.Name is "HomeBuild-staging-Compute" or "HomeBuild-staging-Migrations") // Lab 5 moved the migrations task
            .SelectMany(s => s.Resources.Select(r => r.Value!))
            .Where(r => r["Type"]!.GetValue<string>() == type)
            .Select(r => r["Properties"]!.AsObject());

    [Test]
    public async Task The_API_and_web_app_are_Express_Mode_services_checked_on_ready()
    {
        var services = Compute("AWS::ECS::ExpressGatewayService").ToList();

        await Assert.That(services.Count).IsEqualTo(2);
        foreach (var service in services)
        {
            await Assert.That(service["HealthCheckPath"]!.GetValue<string>()).IsEqualTo("/ready");
            // Express Mode runs x86_64 by default and CloudFormation can't set it: our own task definition must be used.
            await Assert.That(service.ContainsKey("TaskDefinitionArn")).IsTrue();
        }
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
        var workers = Compute("AWS::ECS::Service").Single();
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