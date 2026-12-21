using Amazon.CDK;
using Amazon.CDK.AWS.ECS;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.Logs;

using Constructs;

using SecretsManager = Amazon.CDK.AWS.SecretsManager;

namespace Infra;

/// <summary>
/// The migration task, in its own stack so scripts/deploy.sh can point it at a new image and run it before
/// Compute (and the services) change. It has its own cluster (clusters cost nothing), so it never depends on the stack
/// it runs ahead of. The task applies the bundles as the RDS master user, then gives homebuild_app its login.
/// </summary>
#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class MigrationsStack : Stack
#pragma warning restore CA1711
{
    public MigrationsStack(Construct scope, string id, IStackProps props, HomeBuildEnvironment environment,
        NetworkStack network, DataStack data, RegistryStack registry, string imageTag)
        : base(scope, id, props)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(registry);

        var cluster = new Cluster(this, "Cluster", new ClusterProps
        {
            ClusterName = environment.ResourceName("migrations"),
            Vpc = network.Vpc,
            ContainerInsightsV2 = ContainerInsights.DISABLED,
        });

        var master = SecretsManager.Secret.FromSecretCompleteArn(this, "MasterSecret", data.SecretArn);
        TaskDefinition = new FargateTaskDefinition(this, "Migrations", new FargateTaskDefinitionProps
        {
            Family = environment.ResourceName("migrations"),
            // Named, so the deploy role (CiStack) can pass exactly these two: generated names are cut short.
            TaskRole = new Role(this, "TaskRole", new RoleProps
            {
                RoleName = environment.ResourceName("migrations-task"),
                AssumedBy = new ServicePrincipal("ecs-tasks.amazonaws.com"),
            }),
            ExecutionRole = new Role(this, "ExecutionRole", new RoleProps
            {
                RoleName = environment.ResourceName("migrations-execution"),
                AssumedBy = new ServicePrincipal("ecs-tasks.amazonaws.com"),
            }),
            Cpu = 256,
            MemoryLimitMiB = 512,
            RuntimePlatform = new RuntimePlatform
            {
                CpuArchitecture = CpuArchitecture.ARM64,
                OperatingSystemFamily = OperatingSystemFamily.LINUX,
            },
        });
        TaskDefinition.AddContainer("migrations", new ContainerDefinitionOptions
        {
            Image = ContainerImage.FromEcrRepository(registry.Repositories["migrations"], imageTag),
            Logging = LogDriver.AwsLogs(new AwsLogDriverProps
            {
                StreamPrefix = "migrations",
                LogGroup = Logs = new LogGroup(this, "Logs", new LogGroupProps
                {
                    LogGroupName = $"/ecs/{environment.ResourceName("migrate")}",
                    Retention = RetentionDays.ONE_WEEK,
                    RemovalPolicy = RemovalPolicy.DESTROY,
                }),
            }),
            Environment = new Dictionary<string, string>
            {
                ["Database__Host"] = data.Endpoint,
                ["Database__Name"] = "homebuild",
            },
            Secrets = new Dictionary<string, Amazon.CDK.AWS.ECS.Secret>
            {
                ["Owner__Username"] = Amazon.CDK.AWS.ECS.Secret.FromSecretsManager(master, "username"),
                ["Owner__Password"] = Amazon.CDK.AWS.ECS.Secret.FromSecretsManager(master, "password"),
                ["App__Password"] = Amazon.CDK.AWS.ECS.Secret.FromSecretsManager(data.AppSecret, "password"),
            },
        });

        // What `aws ecs run-task` needs to start the task in the migration security group (scripts/deploy.sh).
        _ = new CfnOutput(this, "LogGroupName", new CfnOutputProps { Value = Logs.LogGroupName });
        _ = new CfnOutput(this, "ClusterName", new CfnOutputProps { Value = cluster.ClusterName });
        _ = new CfnOutput(this, "MigrationsTaskDefinition", new CfnOutputProps { Value = TaskDefinition.TaskDefinitionArn });
        _ = new CfnOutput(this, "MigrationsSecurityGroup", new CfnOutputProps { Value = network.MigrationSecurityGroup.SecurityGroupId });
        _ = new CfnOutput(this, "PublicSubnets", new CfnOutputProps
        {
            Value = Fn.Join(",", network.Vpc.PublicSubnets.Select(s => s.SubnetId).ToArray()),
        });

        Guardrails.Acknowledge(cluster, "ECS4", "Container Insights bills per metric; the task logs to CloudWatch.");
        Guardrails.Acknowledge(TaskDefinition.ExecutionRole!, "IAM5[Resource::*]", "ecr:GetAuthorizationToken has no "
            + "resource-level permissions: AWS allows it only on *.");
        Guardrails.Acknowledge(TaskDefinition, "ECS2", "Environment variables hold only the database host and name; every "
            + "secret is injected from Secrets Manager.");
    }

    public FargateTaskDefinition TaskDefinition { get; }

    public LogGroup Logs { get; private set; } = null!;
}