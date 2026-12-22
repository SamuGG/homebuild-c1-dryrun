using Amazon.CDK;
using Amazon.CDK.AWS.EC2;

using Constructs;

namespace Infra;

/// <summary>
/// A VPC across two Availability Zones with public and isolated subnets only, and no NAT gateway. Tasks run in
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
            // log group keeps logs forever. Nothing here uses the default group: every resource has its own.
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

        // The API's internal load balancer (ComputeStack.BlueGreenApi). Its rules are all here, with the groups they name:
        // a rule in another stack that names a group here makes the stacks depend on each other both ways.
        LoadBalancerSecurityGroup = new SecurityGroup(this, "ApiLoadBalancer", new SecurityGroupProps
        {
            Vpc = Vpc,
            SecurityGroupName = environment.ResourceName("api-load-balancer"),
            Description = "HomeBuild API load balancer (internal): CloudFront VPC origin and the release check",
            AllowAllOutbound = false,
        });
        // CloudFront's VPC origin connects from CloudFront's origin-facing addresses (an AWS-managed prefix list), not from
        // its interfaces' VPC addresses: a rule for the VPC's range lets nothing in (504 after 30 s). The list's ID is per
        // Region and recorded in cdk.json (aws ec2 describe-managed-prefix-lists --filters
        // Name=prefix-list-name,Values=com.amazonaws.global.cloudfront.origin-facing), so synthesis needs no AWS lookup.
        var originFacing = this.Node.TryGetContext($"homebuild:cloudFrontOriginFacingPrefixList:{Region}") as string
            ?? throw new InvalidOperationException($"Add homebuild:cloudFrontOriginFacingPrefixList:{Region} to cdk.json.");
        LoadBalancerSecurityGroup.AddIngressRule(Peer.PrefixList(originFacing), Port.Tcp(80), "CloudFront VPC origin");
        // The release check (a Lambda) calls green tasks through the test listener only.
        ReleaseCheckSecurityGroup = new SecurityGroup(this, "ApiReleaseCheck", new SecurityGroupProps
        {
            Vpc = Vpc,
            SecurityGroupName = environment.ResourceName("api-release-check"),
            Description = "HomeBuild API release check: only to the API load balancer test listener",
            AllowAllOutbound = false,
        });
        LoadBalancerSecurityGroup.Connections.AllowFrom(ReleaseCheckSecurityGroup, Port.Tcp(8080), "Release check");
        AppSecurityGroup = new SecurityGroup(this, "App", new SecurityGroupProps
        {
            Vpc = Vpc,
            SecurityGroupName = environment.ResourceName("app"),
            Description = "HomeBuild API, web and worker tasks: inbound only from the load balancer",
            AllowAllOutbound = true, // Cognito's keys, Stripe and AWS APIs, directly from the public subnets
        });
        AppSecurityGroup.Connections.AllowFrom(LoadBalancerSecurityGroup, Port.Tcp(8080), "API load balancer");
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

    public SecurityGroup ReleaseCheckSecurityGroup { get; }
}