using Amazon.CDK;
using Amazon.CDK.AWS.EC2;

using Constructs;

namespace Infra;

/// <summary>
/// C12 Lab 2: a VPC across two Availability Zones with public and isolated subnets only, and no NAT gateway. Tasks run in
/// the public subnets with public IPs and reach the internet directly; S3 traffic stays inside AWS through a free gateway
/// endpoint; the database lives in the isolated subnets, which have no route out at all.
/// </summary>
#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class NetworkStack : Stack
#pragma warning restore CA1711
{
    public NetworkStack(Construct scope, string id, IStackProps props, HomeBuildEnvironment environment) : base(scope, id, props)
    {
        ArgumentNullException.ThrowIfNull(environment);

        Vpc = new Vpc(this, "Vpc", new VpcProps
        {
            VpcName = environment.Prefix,
            MaxAzs = 2,
            NatGateways = 0,
            // CDK restricts the default security group with a helper Lambda that the tag aspect can't reach and whose run-time
            // log group keeps logs forever (C12 Lab 2). Nothing here uses the default group: every resource has its own.
            RestrictDefaultSecurityGroup = false,
            SubnetConfiguration =
            [
                new SubnetConfiguration { Name = "public", SubnetType = SubnetType.PUBLIC, CidrMask = 24 },
                new SubnetConfiguration { Name = "isolated", SubnetType = SubnetType.PRIVATE_ISOLATED, CidrMask = 24 },
            ],
            GatewayEndpoints = new Dictionary<string, IGatewayVpcEndpointOptions>
            {
                ["S3"] = new GatewayVpcEndpointOptions { Service = GatewayVpcEndpointAwsService.S3 },
            },
        });

        // Lab 3 puts the load balancer in front; the app's tasks accept traffic only from it.
        LoadBalancerSecurityGroup = new SecurityGroup(this, "LoadBalancer", new SecurityGroupProps
        {
            Vpc = Vpc,
            SecurityGroupName = environment.ResourceName("load-balancer"),
            Description = "HomeBuild load balancer: HTTPS and HTTP from the internet",
            AllowAllOutbound = false,
        });
        AppSecurityGroup = new SecurityGroup(this, "App", new SecurityGroupProps
        {
            Vpc = Vpc,
            SecurityGroupName = environment.ResourceName("app"),
            Description = "HomeBuild API, web and worker tasks: inbound only from the load balancer",
            AllowAllOutbound = true, // Cognito's keys, Stripe and AWS APIs, directly from the public subnets
        });
        MigrationSecurityGroup = new SecurityGroup(this, "Migration", new SecurityGroupProps
        {
            Vpc = Vpc,
            SecurityGroupName = environment.ResourceName("migration"),
            Description = "HomeBuild migration task: no inbound",
            AllowAllOutbound = true,
        });

        Guardrails.Acknowledge(Vpc, "VPC7", "No flow logs: a demo environment that is destroyed after each session; "
            + "flow logs would add a log group and cost for traffic nobody reviews.");
    }

    public Vpc Vpc { get; }

    public SecurityGroup LoadBalancerSecurityGroup { get; }

    public SecurityGroup AppSecurityGroup { get; }

    public SecurityGroup MigrationSecurityGroup { get; }
}