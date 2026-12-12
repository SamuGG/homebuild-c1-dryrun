using System.Text.Json.Nodes;

using Infra;

namespace HomeBuild.Infra.Tests;

/// <summary>C12 Lab 2: staging's network and database, checked on the synthesised templates.</summary>
public class NetworkTests
{
    private static IEnumerable<(string Stack, string Id, JsonNode Resource)> StagingResources(string type) =>
        Synthesis.Of(HomeBuildEnvironment.Staging)
            .SelectMany(s => s.Resources.Select(r => (s.Name, r.Key, r.Value!)))
            .Where(r => r.Item3["Type"]!.GetValue<string>() == type);

    private static JsonObject DataResource(string type) =>
        StagingResources(type).Single(r => r.Stack == "HomeBuild-staging-Data").Resource["Properties"]!.AsObject();

    [Test]
    public async Task There_is_no_NAT_gateway()
    {
        await Assert.That(StagingResources("AWS::EC2::NatGateway")).IsEmpty();
    }

    [Test]
    public async Task The_VPC_has_two_public_and_two_isolated_subnets_and_an_S3_gateway_endpoint()
    {
        var subnets = StagingResources("AWS::EC2::Subnet").ToList();
        var endpoints = StagingResources("AWS::EC2::VPCEndpoint").Select(e => e.Resource["Properties"]!).ToList();

        await Assert.That(subnets).Count().IsEqualTo(4);
        // Only public subnets get a route to the internet gateway; isolated ones have no default route at all.
        await Assert.That(StagingResources("AWS::EC2::Route").Count()).IsEqualTo(2);
        await Assert.That(endpoints).Count().IsEqualTo(1);
        await Assert.That(endpoints[0]["VpcEndpointType"]?.GetValue<string>()).IsEqualTo("Gateway");
        await Assert.That(endpoints[0]["ServiceName"]!.ToJsonString()).Contains(".s3");
    }

    [Test]
    public async Task The_database_has_no_public_endpoint_and_is_encrypted()
    {
        var database = DataResource("AWS::RDS::DBInstance");

        await Assert.That(database["PubliclyAccessible"]!.GetValue<bool>()).IsFalse();
        await Assert.That(database["StorageEncrypted"]!.GetValue<bool>()).IsTrue();
        await Assert.That(database["MultiAZ"]!.GetValue<bool>()).IsFalse();
        await Assert.That(database["DBInstanceClass"]!.GetValue<string>()).IsEqualTo("db.t4g.micro");
        await Assert.That(database["AutoMinorVersionUpgrade"]!.GetValue<bool>()).IsTrue();
        // RDS creates and keeps the master password in Secrets Manager: none appears in the template.
        await Assert.That(database["ManageMasterUserPassword"]!.GetValue<bool>()).IsTrue();
        await Assert.That(database.ContainsKey("MasterUserPassword")).IsFalse();
    }

    [Test]
    public async Task Only_the_app_and_migration_tasks_reach_the_database()
    {
        var groups = DataResource("AWS::EC2::SecurityGroup");
        var ingress = StagingResources("AWS::EC2::SecurityGroupIngress")
            .Where(r => r.Stack == "HomeBuild-staging-Data")
            .Select(r => r.Resource["Properties"]!)
            .ToList();

        await Assert.That(groups["SecurityGroupIngress"]).IsNull();
        await Assert.That(ingress).Count().IsEqualTo(2);
        await Assert.That(ingress.All(r => r["FromPort"]!.GetValue<int>() == 5432 && r["CidrIp"] is null)).IsTrue();
        // Each rule's source is a security group exported by the network stack: resolve which one by its group name.
        var networkGroups = StagingResources("AWS::EC2::SecurityGroup")
            .Where(r => r.Stack == "HomeBuild-staging-Network")
            .ToDictionary(r => r.Resource["Properties"]!["GroupName"]!.GetValue<string>(), r => r.Id);
        var sources = ingress
            .Select(r => r["SourceSecurityGroupId"]!["Fn::GetStackOutput"]!)
            .Select(o => (Stack: o["StackName"]!.GetValue<string>(), Output: o["OutputName"]!.GetValue<string>()))
            .ToList();

        await Assert.That(sources.All(s => s.Stack == "HomeBuild-staging-Network")).IsTrue();
        await Assert.That(sources.Select(s => networkGroups.Single(g => s.Output.Contains($"FnGetAtt{g.Value}GroupId",
            StringComparison.Ordinal)).Key)).IsEquivalentTo(["homebuild-staging-app", "homebuild-staging-migration"]);
    }
}