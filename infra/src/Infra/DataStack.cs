using Amazon.CDK;
using Amazon.CDK.AWS.EC2;
using Amazon.CDK.AWS.RDS;

using Constructs;

namespace Infra;

/// <summary>
/// C12 Lab 2: RDS PostgreSQL in the isolated subnets, reachable only from the app and migration security groups.
/// The master password is created and rotated by RDS in Secrets Manager (<c>ManageMasterUserPassword</c>), so no
/// password ever passes through CDK, a template or this repository.
/// </summary>
#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class DataStack : Stack
#pragma warning restore CA1711
{
    // RDS offers PostgreSQL 18 at most (18.7 in eu-west-2, December 2026); dev's container runs 19.
    public const string EngineVersion = "18.7";

    public DataStack(Construct scope, string id, IStackProps props, NetworkStack network, HomeBuildEnvironment environment)
        : base(scope, id, props)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(environment);

        SecurityGroup = new SecurityGroup(this, "Database", new SecurityGroupProps
        {
            Vpc = network.Vpc,
            SecurityGroupName = environment.ResourceName("database"),
            Description = "HomeBuild database: PostgreSQL only from the app and migration tasks",
            AllowAllOutbound = false,
        });
        SecurityGroup.AddIngressRule(network.AppSecurityGroup, Port.Tcp(5432), "App tasks");
        SecurityGroup.AddIngressRule(network.MigrationSecurityGroup, Port.Tcp(5432), "Migration task");

        var subnets = new CfnDBSubnetGroup(this, "Subnets", new CfnDBSubnetGroupProps
        {
            DbSubnetGroupName = environment.ResourceName("database"),
            DbSubnetGroupDescription = "HomeBuild database: isolated subnets",
            SubnetIds = network.Vpc.IsolatedSubnets.Select(s => s.SubnetId).ToArray(),
        });

        // L1: the L2 DatabaseInstance in this CDK version can only generate its own secret, not use the RDS-managed one.
        Instance = new CfnDBInstance(this, "Instance", new CfnDBInstanceProps
        {
            DbInstanceIdentifier = environment.ResourceName("db"),
            Engine = "postgres",
            EngineVersion = EngineVersion,
            DbInstanceClass = "db.t4g.micro",
            AllocatedStorage = "20",
            StorageType = "gp3",
            StorageEncrypted = true,
            MultiAz = false,
            PubliclyAccessible = false,
            AutoMinorVersionUpgrade = true,
            DbName = "homebuild",
            MasterUsername = "homebuild",
            ManageMasterUserPassword = true,
            DbSubnetGroupName = subnets.Ref,
            VpcSecurityGroups = [SecurityGroup.SecurityGroupId],
            BackupRetentionPeriod = 1,
            DeletionProtection = false,
            DeleteAutomatedBackups = true,
            CopyTagsToSnapshot = true,
        });
        // Destroyed at the end of every session: no final snapshot to pay for.
        Instance.ApplyRemovalPolicy(RemovalPolicy.DESTROY);

        // CDK 2.278's bundled CloudFormation schema lists PostgreSQL up to 18.6; RDS offers 18.7 (describe-db-engine-versions).
        Validations.Of(Instance).Acknowledge(new Acknowledgment
        {
            Id = "CloudFormation-Validate::E9006",
            Reason = "CDK's schema predates PostgreSQL 18.7, which RDS offers in eu-west-2.",
        });
        Guardrails.Acknowledge(Instance, "RDS3", "Single-AZ by design (brief): a demo database; Multi-AZ doubles the cost.");
        Guardrails.Acknowledge(Instance, "RDS10", "No deletion protection: the environment is destroyed after each session.");
        Guardrails.Acknowledge(Instance, "RDS11", "Default port 5432: the database has no public endpoint and only two "
            + "security groups may reach it, so a non-standard port adds nothing.");
    }

    public SecurityGroup SecurityGroup { get; }

    public CfnDBInstance Instance { get; }

    public string Endpoint => Instance.AttrEndpointAddress;

    /// <summary>The Secrets Manager secret RDS manages for the master user (JSON with username and password).</summary>
    public string SecretArn => Instance.AttrMasterUserSecretSecretArn;
}