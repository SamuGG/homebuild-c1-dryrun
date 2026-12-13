using Amazon.CDK;
using Amazon.CDK.AWS.EC2;
using Amazon.CDK.AWS.ECS;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.Logs;

using Constructs;

using SecretsManager = Amazon.CDK.AWS.SecretsManager;

namespace Infra;

/// <summary>
/// C12 Lab 3: staging's apps. One cluster; the migration task definition (run once by hand in Lab 3, before every
/// deploy from Lab 5); the API and web app as ECS Express Mode services; the workers as a standard Fargate service.
/// Images are pinned by the git SHA passed as context (<c>-c imageTag=…</c>), pushed by scripts/push-images.sh.
/// </summary>
#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class ComputeStack : Stack
#pragma warning restore CA1711
{
    public ComputeStack(Construct scope, string id, IStackProps props, HomeBuildEnvironment environment,
        NetworkStack network, DataStack data, RegistryStack registry, string imageTag,
        IdentityStack identity, StorageStack storage, MessagingStack messaging, SchedulingStack scheduling,
        string webUrl)
        : base(scope, id, props)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(messaging);
        ArgumentNullException.ThrowIfNull(scheduling);
        this.environment = environment;
        this.network = network;

        Cluster = new Cluster(this, "Cluster", new ClusterProps
        {
            ClusterName = environment.Prefix,
            Vpc = network.Vpc,
            ContainerInsightsV2 = ContainerInsights.DISABLED, // per-metric cost; the apps send traces and logs themselves
        });

        var master = SecretsManager.Secret.FromSecretCompleteArn(this, "MasterSecret", data.SecretArn);

        Migrations = new FargateTaskDefinition(this, "Migrations", new FargateTaskDefinitionProps
        {
            Family = environment.ResourceName("migrations"),
            Cpu = 256,
            MemoryLimitMiB = 512,
            RuntimePlatform = new RuntimePlatform
            {
                CpuArchitecture = CpuArchitecture.ARM64,
                OperatingSystemFamily = OperatingSystemFamily.LINUX,
            },
        });
        Migrations.AddContainer("migrations", new ContainerDefinitionOptions
        {
            Image = ContainerImage.FromEcrRepository(registry.Repositories["migrations"], imageTag),
            Logging = LogDriver.AwsLogs(new AwsLogDriverProps
            {
                StreamPrefix = "migrations",
                LogGroup = LogGroup(environment, "migrations"),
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

        // What `aws ecs run-task` needs to start the migration task in the migration security group.
        _ = new CfnOutput(this, "ClusterName", new CfnOutputProps { Value = Cluster.ClusterName });
        _ = new CfnOutput(this, "MigrationsTaskDefinition", new CfnOutputProps { Value = Migrations.TaskDefinitionArn });
        _ = new CfnOutput(this, "MigrationsSecurityGroup", new CfnOutputProps { Value = network.MigrationSecurityGroup.SecurityGroupId });
        _ = new CfnOutput(this, "PublicSubnets", new CfnOutputProps
        {
            Value = Fn.Join(",", network.Vpc.PublicSubnets.Select(s => s.SubnetId).ToArray()),
        });

        // The API (C11's image) behind Express Mode's HTTPS load balancer. It assumes C9's ApiRole and C5's UploadRole as in
        // dev; Lab 4 narrows these task roles.
        var apiTask = TaskRole("api");
        apiTask.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["sts:AssumeRole"],
            Resources = [messaging.Outputs["ApiRoleArn"], storage.Outputs["UploadRoleArn"]],
        }));
        // Lab 3's Break deploys a bad API image alone: -c apiImageTag=<tag> overrides the tag for the API only.
        var apiImageTag = Node.TryGetContext("apiImageTag") as string ?? imageTag;
        Api = ExpressService("api", registry, apiImageTag, data, apiTask, new Dictionary<string, string>
        {
            ["ConnectionStrings__HomeBuild"] = $"Host={data.Endpoint};Database=homebuild;Username=homebuild_app;SSL Mode=Require",
            ["Cognito__Issuer"] = identity.Outputs["Issuer"],
            ["Cognito__AllowedClientIds__0"] = identity.Outputs["WebClientId"],
            ["Cognito__AllowedClientIds__1"] = identity.Outputs["DevToolsClientId"],
            ["Messaging__TopicArn"] = messaging.Outputs["TopicArn"],
            ["Messaging__RoleArn"] = messaging.Outputs["ApiRoleArn"],
            ["Messaging__PaymentsQueueUrl"] = messaging.Outputs["PaymentsQueueUrl"],
            ["Messaging__ExtrasQueueUrl"] = messaging.Outputs["ExtrasQueueUrl"],
            ["Storage__BucketName"] = storage.Outputs["BucketName"],
            ["Storage__UploadRoleArn"] = storage.Outputs["UploadRoleArn"],
            ["Scheduling__QueueUrl"] = scheduling.Outputs["ScheduledQueueUrl"],
            ["Scheduling__QueueArn"] = scheduling.Outputs["ScheduledQueueArn"],
            ["Scheduling__SchedulerRoleArn"] = scheduling.Outputs["SchedulerRoleArn"],
            ["Payments__WebBaseUrl"] = $"{webUrl}/", // Stripe Checkout's return pages
        });
        _ = new CfnOutput(this, "ApiEndpoint", new CfnOutputProps { Value = Api.AttrEndpoint });

        // The web app, also on Express Mode. Two tasks, so a signed-in session must survive moving between them (the
        // shared Data Protection key ring). It calls the API through the API's public HTTPS endpoint.
        Web = ExpressService("web", registry, imageTag, data, TaskRole("web"), new Dictionary<string, string>
        {
            ["Api__BaseUrl"] = $"{Api.AttrEndpoint}/",
            ["Cognito__Issuer"] = identity.Outputs["Issuer"],
            ["Cognito__Domain"] = identity.Outputs["ManagedLoginDomain"],
            ["Cognito__ClientId"] = identity.Outputs["WebClientId"],
        }, minTasks: 2, secrets: new()
        {
            // The web client is confidential (C4): Cognito rejects the code exchange without its secret.
            ["Cognito__ClientSecret"] = Amazon.CDK.AWS.ECS.Secret.FromSecretsManager(identity.WebClientSecret!),
        });
        _ = new CfnOutput(this, "WebEndpoint", new CfnOutputProps { Value = Web.AttrEndpoint });

        // The workers take no traffic: a plain Fargate service, one task, rolling deploys with the circuit breaker.
        var workersRole = TaskRole("workers");
        workersRole.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["sts:AssumeRole"],
            Resources = [messaging.Outputs["ContractsWorkerRoleArn"]],
        }));
        var workersTask = AppTask("workers", registry, imageTag, data, workersRole, new Dictionary<string, string>
        {
            ["ConnectionStrings__HomeBuild"] = $"Host={data.Endpoint};Database=homebuild;Username=homebuild_app;SSL Mode=Require",
            ["Messaging__TopicArn"] = messaging.Outputs["TopicArn"],
            ["Messaging__RoleArn"] = messaging.Outputs["ContractsWorkerRoleArn"],
            ["Contracts__RoleArn"] = messaging.Outputs["ContractsWorkerRoleArn"],
            ["Contracts__QueueUrl"] = messaging.Outputs["ContractsQueueUrl"],
            ["Contracts__BucketName"] = storage.Outputs["BucketName"],
        });
        Workers = new FargateService(this, "WorkersService", new FargateServiceProps
        {
            ServiceName = environment.ResourceName("workers"),
            Cluster = Cluster,
            TaskDefinition = workersTask,
            DesiredCount = 1,
            AssignPublicIp = true, // no NAT gateway: public subnets reach ECR, SQS and SNS directly
            VpcSubnets = new SubnetSelection { SubnetType = SubnetType.PUBLIC },
            SecurityGroups = [network.AppSecurityGroup],
            CircuitBreaker = new DeploymentCircuitBreaker { Enable = true, Rollback = true },
            MinHealthyPercent = 100,
            MaxHealthyPercent = 200,
        });

        Guardrails.Acknowledge(Cluster, "ECS4", "Container Insights bills per metric; the apps send their own traces and logs.");
        Guardrails.Acknowledge(Migrations.ExecutionRole!, "IAM5[Resource::*]", "ecr:GetAuthorizationToken has no resource-level "
            + "permissions: AWS allows it only on *.");
        Guardrails.Acknowledge(Migrations, "ECS2", "Environment variables hold only the database host and name; every "
            + "secret is injected from Secrets Manager.");
    }

    private readonly HomeBuildEnvironment environment;
    private readonly NetworkStack network;

    public Cluster Cluster { get; }

    public CfnExpressGatewayService? Api { get; private set; }

    public CfnExpressGatewayService? Web { get; private set; }

    public FargateService? Workers { get; private set; }

    public FargateTaskDefinition Migrations { get; }

    /// <summary>A task role for one app, allowed to keep that app's Data Protection key ring under its own SSM prefix.</summary>
    private Role TaskRole(string app)
    {
        var role = new Role(this, $"{app}TaskRole", new RoleProps
        {
            RoleName = environment.ResourceName($"{app}-task"),
            AssumedBy = new ServicePrincipal("ecs-tasks.amazonaws.com"),
        });
        // The apps read their settings from /homebuild/{env}/ (C4 Lab 7) and keep the key ring under its own prefix.
        string Parameters(string path) => Arn.Format(new ArnComponents
        {
            Service = "ssm",
            Resource = "parameter",
            ResourceName = path,
            ArnFormat = ArnFormat.SLASH_RESOURCE_NAME,
        }, this);
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["ssm:GetParametersByPath"],
            Resources = [Parameters($"homebuild/{environment.Name}/*")],
        }));
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["ssm:PutParameter"],
            Resources = [Parameters($"homebuild/{environment.Name}/data-protection/{app}*")],
        }));
        var account = Token.IsUnresolved(Account) ? "<AWS::AccountId>" : Account;
        Guardrails.Acknowledge(role, $"IAM5[Resource::arn:aws:ssm:eu-west-2:{account}:parameter/homebuild/{environment.Name}/*]",
            $"The app reads every setting under its environment's path (/homebuild/{environment.Name}/), by path.");
        Guardrails.Acknowledge(role, $"IAM5[Resource::arn:aws:ssm:eu-west-2:{account}:parameter/homebuild/{environment.Name}/data-protection/{app}*]",
            "The key ring's parameters are named by the library under its prefix "
            + $"(/homebuild/{environment.Name}/data-protection/{app}/…), so the resource ends in a wildcard.");
        return role;
    }

    /// <summary>
    /// One app's ARM64 (Graviton, as C11's images) Fargate task definition: one container named Main on port 8080 (the
    /// .NET images' default), with the shared settings for a deployed copy (environment name, forwarded headers from the
    /// VPC, the database password, the Data Protection key ring).
    /// </summary>
    private FargateTaskDefinition AppTask(string app, RegistryStack registry, string imageTag, DataStack data,
        Role taskRole, Dictionary<string, string> settings, Dictionary<string, Amazon.CDK.AWS.ECS.Secret>? secrets = null)
    {
        var task = new FargateTaskDefinition(this, $"{app}Task", new FargateTaskDefinitionProps
        {
            Family = environment.ResourceName(app),
            Cpu = 512,
            MemoryLimitMiB = 1024,
            TaskRole = taskRole,
            RuntimePlatform = new RuntimePlatform
            {
                CpuArchitecture = CpuArchitecture.ARM64,
                OperatingSystemFamily = OperatingSystemFamily.LINUX,
            },
        });
        _ = task.AddContainer("Main", new ContainerDefinitionOptions
        {
            ContainerName = "Main",
            Image = ContainerImage.FromEcrRepository(registry.Repositories[app], imageTag),
            PortMappings = [new PortMapping { Name = "http", ContainerPort = 8080, Protocol = Amazon.CDK.AWS.ECS.Protocol.TCP }],
            Logging = LogDriver.AwsLogs(new AwsLogDriverProps { StreamPrefix = app, LogGroup = LogGroup(environment, app) }),
            Environment = new Dictionary<string, string>(settings)
            {
                ["ForwardedHeaders__KnownNetwork"] = network.Vpc.VpcCidrBlock,
                // The apps pick their SSM path and appsettings from the environment name (C4 Lab 7).
                ["ASPNETCORE_ENVIRONMENT"] = char.ToUpperInvariant(environment.Name[0]) + environment.Name[1..],
                ["DOTNET_ENVIRONMENT"] = char.ToUpperInvariant(environment.Name[0]) + environment.Name[1..],
                ["DataProtection__SsmPrefix"] = $"/homebuild/{environment.Name}/data-protection/{app}",
            },
            Secrets = new Dictionary<string, Amazon.CDK.AWS.ECS.Secret>
            {
                ["Database__Password"] = Amazon.CDK.AWS.ECS.Secret.FromSecretsManager(data.AppSecret, "password"),
            }.Concat(secrets ?? []).ToDictionary(),
        });

        Guardrails.Acknowledge(task, "ECS2", "Environment variables hold only non-secret settings (stack outputs); the database "
            + "password is injected from Secrets Manager.");
        Guardrails.Acknowledge(task.ExecutionRole!, "IAM5[Resource::*]", "ecr:GetAuthorizationToken has no resource-level "
            + "permissions: AWS allows it only on *.");
        return task;
    }

    /// <summary>
    /// An ECS Express Mode service (CDK has only the L1): ECS creates the HTTPS load balancer, target group, security
    /// groups and scaling. Express Mode runs x86_64 unless told otherwise, and CloudFormation can't set its architecture,
    /// so the service gets its own Fargate task definition (ARM64, Graviton, as C11's images): the container must be named
    /// Main with one named TCP port. Tasks run in the public subnets in the app security group, with the shared settings
    /// for a deployed copy (forwarded headers from the VPC, the database password, the Data Protection key ring).
    /// </summary>
    private CfnExpressGatewayService ExpressService(string app, RegistryStack registry, string imageTag, DataStack data,
        Role taskRole, Dictionary<string, string> settings, int minTasks = 1,
        Dictionary<string, Amazon.CDK.AWS.ECS.Secret>? secrets = null)
    {
        var task = AppTask(app, registry, imageTag, data, taskRole, settings, secrets);

        var infrastructure = new Role(this, $"{app}InfrastructureRole", new RoleProps
        {
            RoleName = environment.ResourceName($"{app}-infrastructure"),
            AssumedBy = new ServicePrincipal("ecs.amazonaws.com"),
            ManagedPolicies = [ManagedPolicy.FromAwsManagedPolicyName("service-role/AmazonECSInfrastructureRoleforExpressGatewayServices")],
        });

        // Rolling deploys with the circuit breaker and automatic rollback are Express Mode's own behaviour: the L1 has no
        // deployment configuration to set. Lab 3's Break showed it ("Service deployment rolled back because the circuit
        // breaker threshold was exceeded", about 21 minutes, the old task serving throughout).
        var service = new CfnExpressGatewayService(this, $"{app}Service", new CfnExpressGatewayServiceProps
        {
            ServiceName = environment.ResourceName(app),
            Cluster = Cluster.ClusterName,
            InfrastructureRoleArn = infrastructure.RoleArn,
            TaskDefinitionArn = task.TaskDefinitionArn,
            HealthCheckPath = "/ready",
            NetworkConfiguration = new CfnExpressGatewayService.ExpressGatewayServiceNetworkConfigurationProperty
            {
                Subnets = network.Vpc.PublicSubnets.Select(s => s.SubnetId).ToArray(),
                SecurityGroups = [network.AppSecurityGroup.SecurityGroupId],
            },
            ScalingTarget = new CfnExpressGatewayService.ExpressGatewayScalingTargetProperty
            {
                MinTaskCount = minTasks,
                MaxTaskCount = minTasks + 1,
            },
        });
        // ECS checks the roles when it creates the service: their policies must exist first.
        service.Node.AddDependency(task, infrastructure, taskRole);
        Guardrails.Acknowledge(infrastructure, "IAM4[Policy::arn:<AWS::Partition>:iam::aws:policy/service-role/AmazonECSInfrastructureRoleforExpressGatewayServices]",
            "Express Mode requires this managed policy for the load balancer, target groups, security groups and scaling it creates.");
        return service;
    }

    private LogGroup LogGroup(HomeBuildEnvironment environment, string name) => new(this, $"{name}Logs", new LogGroupProps
    {
        LogGroupName = $"/ecs/{environment.ResourceName(name)}",
        Retention = RetentionDays.ONE_WEEK,
        RemovalPolicy = RemovalPolicy.DESTROY,
    });
}