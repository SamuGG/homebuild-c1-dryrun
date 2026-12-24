using Amazon.CDK;
using Amazon.CDK.AWS.CloudFront;
using Amazon.CDK.AWS.CloudFront.Origins;
using Amazon.CDK.AWS.CloudWatch;
using Amazon.CDK.AWS.EC2;
using Amazon.CDK.AWS.ECS;
using Amazon.CDK.AWS.ElasticLoadBalancingV2;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.Lambda;
using Amazon.CDK.AWS.Logs;

using Constructs;

using ElbHealthCheck = Amazon.CDK.AWS.ElasticLoadBalancingV2.HealthCheck;
using CloudFrontDistribution = Amazon.CDK.AWS.CloudFront.Distribution;
using LambdaFunction = Amazon.CDK.AWS.Lambda.Function;
using LambdaFunctionProps = Amazon.CDK.AWS.Lambda.FunctionProps;
using VpcOriginFor = Amazon.CDK.AWS.CloudFront.Origins.VpcOrigin_;

namespace Infra;

/// <summary>
/// A deployed environment's apps. One cluster; the API as a Fargate service with ECS blue/green deployments behind its own
/// internal load balancer and CloudFront; the web app as an ECS Express Mode service; the workers as a standard Fargate service.
/// Images are pinned by the git SHA passed as context (<c>-c imageTag=…</c>), pushed by scripts/push-images.sh.
/// </summary>
#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class ComputeStack : Stack
#pragma warning restore CA1711
{
    public ComputeStack(Construct scope, string id, IStackProps props, HomeBuildEnvironment environment,
        NetworkStack network, DataStack data, RegistryStack registry, string imageTag,
        IdentityStack identity, StorageStack storage, MessagingStack messaging, SchedulingStack scheduling,
        OperationsStack operations, string webUrl)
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
        ArgumentNullException.ThrowIfNull(operations);
        this.environment = environment;
        this.network = network;

        Cluster = new Cluster(this, "Cluster", new ClusterProps
        {
            ClusterName = environment.Prefix,
            Vpc = network.Vpc,
            ContainerInsightsV2 = ContainerInsights.DISABLED, // per-metric cost; the apps send traces and logs themselves
        });

        // The migration task is in MigrationsStack, which scripts/deploy.sh runs before this stack changes.
        _ = new CfnOutput(this, "ClusterName", new CfnOutputProps { Value = Cluster.ClusterName });

        // The API, blue/green (BlueGreenApi). It assumes the ApiRole and the UploadRole as in dev.
        var apiTask = TaskRole("api");
        apiTask.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["sts:AssumeRole"],
            Resources = [messaging.Outputs["ApiRoleArn"], storage.Outputs["UploadRoleArn"]],
        }));
        // the Break deploys a bad API image alone: -c apiImageTag=<tag> overrides the tag for the API only.
        var apiImageTag = Node.TryGetContext("apiImageTag") as string ?? imageTag;
        var api = AppTask("api", registry, apiImageTag, data, apiTask, new Dictionary<string, string>
        {
            // Sent back as X-HomeBuild-Release, so a client can see which release answered.
            ["HomeBuild__Release"] = apiImageTag,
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
            ["Scheduling__Group"] = environment.Prefix, // SchedulingStack's group: the role allows no other
            ["Payments__WebBaseUrl"] = $"{webUrl}/", // Stripe Checkout's return pages
        });
        var apiEndpoint = BlueGreenApi(api, operations);
        _ = new CfnOutput(this, "ApiEndpoint", new CfnOutputProps { Value = apiEndpoint });

        // The web app, also on Express Mode. Two tasks, so a signed-in session must survive moving between them (the
        // shared Data Protection key ring). It calls the API through the API's public HTTPS endpoint (CloudFront).
        Web = ExpressService("web", registry, imageTag, data, TaskRole("web"), new Dictionary<string, string>
        {
            ["Api__BaseUrl"] = $"{apiEndpoint}/",
            ["Cognito__Issuer"] = identity.Outputs["Issuer"],
            ["Cognito__Domain"] = identity.Outputs["ManagedLoginDomain"],
            ["Cognito__ClientId"] = identity.Outputs["WebClientId"],
        }, minTasks: 2, secrets: new()
        {
            // The web client is confidential: Cognito rejects the code exchange without its secret.
            ["Cognito__ClientSecret"] = Amazon.CDK.AWS.ECS.Secret.FromSecretsManager(identity.WebClientSecret!),
        });
        // The web app's /ready calls the API. Its API address is CloudFront's, which exists long before the API has a task,
        // so without this the web service starts first, never gets ready, and its first deployment fails.
        Web.Node.AddDependency(Api!);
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
    }

    private readonly HomeBuildEnvironment environment;
    private readonly NetworkStack network;

    public Cluster Cluster { get; }

    public FargateService? Api { get; private set; }

    public CfnExpressGatewayService? Web { get; private set; }

    public FargateService? Workers { get; private set; }

    /// <summary>A task role for one app, allowed to keep that app's Data Protection key ring under its own SSM prefix.</summary>
    private Role TaskRole(string app)
    {
        var role = new Role(this, $"{app}TaskRole", new RoleProps
        {
            RoleName = environment.ResourceName($"{app}-task"),
            AssumedBy = new ServicePrincipal("ecs-tasks.amazonaws.com"),
        });
        // The apps read their settings from /homebuild/{env}/ and keep the key ring under its own prefix.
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
        // The CloudWatch agent beside each app signs with this role. AWS suggests CloudWatchAgentServerPolicy, which also
        // allows creating and writing any log group in the account and reading EC2 tags; these two are what traces and
        // metrics need, and neither has resource-level permissions.
        role.AddToPolicy(Guardrails.Allow(["xray:PutTraceSegments", "cloudwatch:PutMetricData"], "*"));
        Guardrails.Acknowledge(role, "IAM5[Resource::*]",
            "xray:PutTraceSegments and cloudwatch:PutMetricData have no resource-level permissions: AWS allows them only on *.");
        return role;
    }

    // Pinned: a new agent arrives in a reviewed change, never with a restart.
    private const string AgentImage = "public.ecr.aws/cloudwatch-agent/cloudwatch-agent:1.300076.0b2314";

    // The agent's own section for OpenTelemetry (1.300070 and later), on localhost only: containers in a task share it.
    // The agent works out the Region, the endpoints and the signing itself.
    private const string AgentConfiguration = """
        {"opentelemetry":{"collect":{"otlp":{"grpc_endpoint":"127.0.0.1:4317","http_endpoint":"127.0.0.1:4318"}}}}
        """;

    /// <summary>
    /// The CloudWatch agent as a second container: the app speaks plain OpenTelemetry to localhost, and the agent signs and
    /// forwards it. Not essential, so the app serves on without it, and restarted by ECS if it stops. Its memory limit keeps
    /// a runaway agent from taking the app's.
    /// </summary>
    private static void AddAgent(FargateTaskDefinition task, string app, ILogGroup logs) =>
        task.AddContainer("Agent", new ContainerDefinitionOptions
        {
            ContainerName = "cloudwatch-agent",
            Image = ContainerImage.FromRegistry(AgentImage),
            Essential = false,
            EnableRestartPolicy = true,
            MemoryLimitMiB = 256,
            Environment = new Dictionary<string, string> { ["CW_CONFIG_CONTENT"] = AgentConfiguration },
            Logging = LogDriver.AwsLogs(new AwsLogDriverProps { StreamPrefix = $"{app}-agent", LogGroup = logs }),
        });

    /// <summary>
    /// One app's ARM64 (Graviton, as the images) Fargate task definition: one container named Main on port 8080 (the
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
        var logs = LogGroup(environment, app);
        // the Break: -c traceSampleRatio=0 deploys another share than the environment's.
        var sampleRatio = Node.TryGetContext("traceSampleRatio") as string
            ?? environment.TraceSampleRatio.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _ = task.AddContainer("Main", new ContainerDefinitionOptions
        {
            ContainerName = "Main",
            Image = ContainerImage.FromEcrRepository(registry.Repositories[app], imageTag),
            PortMappings = [new PortMapping { Name = "http", ContainerPort = 8080, Protocol = Amazon.CDK.AWS.ECS.Protocol.TCP }],
            Logging = LogDriver.AwsLogs(new AwsLogDriverProps { StreamPrefix = app, LogGroup = logs }),
            Environment = new Dictionary<string, string>(settings)
            {
                ["ForwardedHeaders__KnownNetwork"] = network.Vpc.VpcCidrBlock,
                // The apps pick their SSM path and appsettings from the environment name.
                ["ASPNETCORE_ENVIRONMENT"] = char.ToUpperInvariant(environment.Name[0]) + environment.Name[1..],
                ["DOTNET_ENVIRONMENT"] = char.ToUpperInvariant(environment.Name[0]) + environment.Name[1..],
                ["DataProtection__SsmPrefix"] = $"/homebuild/{environment.Name}/data-protection/{app}",
                // Traces and metrics go to the agent; logs stay on awslogs, or every line would be paid for twice.
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://localhost:4317",
                ["OTEL_SERVICE_NAME"] = environment.ResourceName(app),
                ["OTEL_RESOURCE_ATTRIBUTES"] = $"deployment.environment.name={environment.Name},service.version={imageTag}",
                ["Telemetry__ExportLogs"] = "false",
                ["Telemetry__SampleRatio"] = sampleRatio,
            },
            Secrets = new Dictionary<string, Amazon.CDK.AWS.ECS.Secret>
            {
                ["Database__Password"] = Amazon.CDK.AWS.ECS.Secret.FromSecretsManager(data.AppSecret, "password"),
            }.Concat(secrets ?? []).ToDictionary(),
        });
        AddAgent(task, app, logs);

        Guardrails.Acknowledge(task, "ECS2", "Environment variables hold only non-secret settings (stack outputs); the database "
            + "password is injected from Secrets Manager.");
        Guardrails.Acknowledge(task.ExecutionRole!, "IAM5[Resource::*]", "ecr:GetAuthorizationToken has no resource-level "
            + "permissions: AWS allows it only on *.");
        return task;
    }

    /// <summary>
    /// An ECS Express Mode service (CDK has only the L1): ECS creates the HTTPS load balancer, target group, security
    /// groups and scaling. Express Mode runs x86_64 unless told otherwise, and CloudFormation can't set its architecture,
    /// so the service gets its own Fargate task definition (ARM64, Graviton, as the images): the container must be named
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
        // deployment configuration to set. the Break showed it ("Service deployment rolled back because the circuit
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

    /// <summary>
    /// The API as a Fargate service with ECS's built-in blue/green deployments. An internal Application Load Balancer in
    /// the isolated subnets has a production listener (80) and a test listener (8080); each new release starts as green
    /// tasks behind the test listener, a lifecycle hook (a Lambda in the VPC) checks them through it, production traffic
    /// then moves to green at once, and ECS watches two alarms (5xx rate, p99 latency) through the bake time, rolling
    /// back to blue if either fires. CloudFront, through a VPC origin, gives the internal load balancer an HTTPS address
    /// (its own *.cloudfront.net certificate), so no domain is needed. Returns that address.
    /// </summary>
    private string BlueGreenApi(FargateTaskDefinition task, OperationsStack operations)
    {
        var loadBalancerGroup = network.LoadBalancerSecurityGroup;

        var loadBalancer = new ApplicationLoadBalancer(this, "ApiLoadBalancer", new ApplicationLoadBalancerProps
        {
            LoadBalancerName = environment.ResourceName("api"),
            Vpc = network.Vpc,
            InternetFacing = false,
            VpcSubnets = new SubnetSelection { SubnetType = SubnetType.PRIVATE_ISOLATED },
            SecurityGroup = loadBalancerGroup,
        });

        ApplicationTargetGroup TargetGroup(string colour) => new(this, $"Api{colour}TargetGroup", new ApplicationTargetGroupProps
        {
            TargetGroupName = environment.ResourceName($"api-{colour.ToLowerInvariant()}"),
            Vpc = network.Vpc,
            Port = 8080,
            Protocol = ApplicationProtocol.HTTP,
            TargetType = TargetType.IP,
            HealthCheck = new ElbHealthCheck
            {
                Path = "/ready",
                Interval = Duration.Seconds(10),
                Timeout = Duration.Seconds(5),
                HealthyThresholdCount = 2,
                UnhealthyThresholdCount = 2,
            },
            // In-flight requests to a task that is leaving get this long to finish (the Break sets it to zero).
            DeregistrationDelay = Duration.Seconds(Node.TryGetContext("apiDeregistrationDelay") is string delay ? int.Parse(delay, System.Globalization.CultureInfo.InvariantCulture) : 30),
        });
        var blue = TargetGroup("Blue");
        var green = TargetGroup("Green");

        var notFound = ListenerAction.FixedResponse(404, new FixedResponseOptions { ContentType = "text/plain", MessageBody = "Not found" });
        var production = loadBalancer.AddListener("Production", new BaseApplicationListenerProps
        {
            Port = 80,
            Protocol = ApplicationProtocol.HTTP,
            Open = false,
            DefaultAction = notFound,
        });
        var test = loadBalancer.AddListener("Test", new BaseApplicationListenerProps
        {
            Port = 8080,
            Protocol = ApplicationProtocol.HTTP,
            Open = false,
            DefaultAction = notFound,
        });
        // ECS moves these rules between blue and green during a deployment; they start on blue.
        var productionRule = new ApplicationListenerRule(this, "ApiProductionRule", new ApplicationListenerRuleProps
        {
            Listener = production,
            Priority = 1,
            Conditions = [ListenerCondition.PathPatterns(["/*"])],
            Action = ListenerAction.Forward([blue]),
        });
        var testRule = new ApplicationListenerRule(this, "ApiTestRule", new ApplicationListenerRuleProps
        {
            Listener = test,
            Priority = 1,
            Conditions = [ListenerCondition.PathPatterns(["/*"])],
            Action = ListenerAction.Forward([blue]),
        });

        // Alarms on the whole load balancer, watched from the start of a deployment to the end of the bake time.
        var minute = Duration.Minutes(1);
        var errorRate = new Alarm(this, "ApiErrorRateAlarm", new AlarmProps
        {
            AlarmName = environment.ResourceName("api-5xx-rate"),
            AlarmDescription = "More than 5% of the API's requests in a minute failed (at least 10 requests): buyers see errors. "
                + OperationsStack.Runbook("api-errors.md"),
            Metric = new MathExpression(new MathExpressionProps
            {
                // The load balancer's own errors (502, 503, 504) count too: with no task to send a request to, it answers 503
                // itself. RequestCount leaves exactly those requests out, so they are added to both halves. A 502 or 504 did
                // reach a task and is counted twice below the line: a full outage then reads 50%, still far over 5%.
                // Each metric is reported only when it isn't zero, and one that's missing would leave no result at all.
                Expression = "IF(FILL(requests, 0) + FILL(own, 0) >= 10, "
                    + "100 * (FILL(errors, 0) + FILL(own, 0)) / (FILL(requests, 0) + FILL(own, 0)), 0)",
                Label = "Failed requests (%)",
                UsingMetrics = new Dictionary<string, IMetric>
                {
                    ["errors"] = loadBalancer.Metrics.HttpCodeTarget(HttpCodeTarget.TARGET_5XX_COUNT, new MetricOptions { Period = minute, Statistic = "Sum" }),
                    ["own"] = loadBalancer.Metrics.HttpCodeElb(HttpCodeElb.ELB_5XX_COUNT, new MetricOptions { Period = minute, Statistic = "Sum" }),
                    ["requests"] = loadBalancer.Metrics.RequestCount(new MetricOptions { Period = minute, Statistic = "Sum" }),
                },
                Period = minute,
            }),
            Threshold = 5,
            EvaluationPeriods = 1,
            ComparisonOperator = ComparisonOperator.GREATER_THAN_THRESHOLD,
            TreatMissingData = TreatMissingData.NOT_BREACHING,
        });
        // One alarm for two readers: it rolls a bad release back, and it emails a person. The latency alarm only does the first.
        OperationsStack.Notify(errorRate, operations.Alerts);
        var latency = new Alarm(this, "ApiLatencyAlarm", new AlarmProps
        {
            AlarmName = environment.ResourceName("api-p99-latency"),
            // One minute, not two: ALB metrics arrive about a minute late, so two periods fired 70 s after a 3-minute bake had
            // ended and the slow release stayed (C13 Lab 5 rehearsal). One period plus the lag fits in the bake.
            AlarmDescription = "The API's p99 response time was over 1.5 s for a minute",
            Metric = loadBalancer.Metrics.TargetResponseTime(new MetricOptions { Period = minute, Statistic = "p99" }),
            Threshold = 1.5,
            EvaluationPeriods = 1,
            ComparisonOperator = ComparisonOperator.GREATER_THAN_THRESHOLD,
            TreatMissingData = TreatMissingData.NOT_BREACHING,
        });

        var service = new FargateService(this, "ApiService", new FargateServiceProps
        {
            ServiceName = environment.ResourceName("api"),
            Cluster = Cluster,
            TaskDefinition = task,
            DesiredCount = 1,
            AssignPublicIp = true, // no NAT gateway: public subnets reach Cognito, Stripe and AWS APIs directly
            VpcSubnets = new SubnetSelection { SubnetType = SubnetType.PUBLIC },
            SecurityGroups = [network.AppSecurityGroup],
            DeploymentStrategy = DeploymentStrategy.BLUE_GREEN,
            // The alarms reported 3.5 to 4.75 minutes after traffic moved, but the bake counts from earlier: a 5-minute bake
            // left 3 min 39 s after the switch, and a slow release outlived it (C13 Lab 5). 8 minutes covers the slowest case.
            BakeTime = Duration.Minutes(8),
            DeploymentAlarms = new DeploymentAlarmConfig
            {
                AlarmNames = [errorRate.AlarmName, latency.AlarmName],
                Behavior = AlarmBehavior.ROLLBACK_ON_ALARM,
            },
            CircuitBreaker = new DeploymentCircuitBreaker { Enable = true, Rollback = true },
            MinHealthyPercent = 100,
            MaxHealthyPercent = 200,
        });
        service.Node.AddDependency(errorRate, latency);
        service.LoadBalancerTarget(new LoadBalancerTargetOptions
        {
            ContainerName = "Main",
            ContainerPort = 8080,
            AlternateTarget = new AlternateTarget("ApiGreen", new AlternateTargetProps
            {
                AlternateTargetGroup = green,
                ProductionListener = ListenerRuleConfiguration.ApplicationListenerRule(productionRule),
                TestListener = ListenerRuleConfiguration.ApplicationListenerRule(testRule),
            }),
        }).AttachToApplicationTargetGroup(blue);
        // The release check: before production traffic moves, green must answer /ready and one catalogue read through the
        // test listener. Anything else (an error, a timeout, a status other than 200) fails the deployment, and ECS rolls back.
        var checkGroup = network.ReleaseCheckSecurityGroup;
        var check = new LambdaFunction(this, "ApiReleaseCheck", new LambdaFunctionProps
        {
            FunctionName = environment.ResourceName("api-release-check"),
            Runtime = Runtime.PYTHON_3_15,
            Architecture = Architecture.ARM_64,
            Handler = "index.handler",
            Code = Code.FromInline(ReleaseCheckSource),
            Timeout = Duration.Seconds(30),
            Vpc = network.Vpc,
            VpcSubnets = new SubnetSelection { SubnetType = SubnetType.PRIVATE_ISOLATED },
            SecurityGroups = [checkGroup],
            Environment = new Dictionary<string, string>
            {
                ["TEST_URL"] = $"http://{loadBalancer.LoadBalancerDnsName}:8080",
                ["TENANT_ID"] = "0199a4f0-0000-7000-8003-000000000001", // the demo tenant: the seeded catalogue
            },
            LogGroup = LogGroup(environment, "api-release-check"),
        });
        // Our own role for ECS to invoke it: the one CDK would generate is created after tags are applied, and allows every
        // version of the function (<arn>:*) where the hook calls the function itself.
        var invoke = new Role(this, "ApiReleaseCheckInvokeRole", new RoleProps
        {
            RoleName = environment.ResourceName("api-release-check-invoke"),
            AssumedBy = new ServicePrincipal("ecs.amazonaws.com"),
        });
        invoke.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["lambda:InvokeFunction"],
            Resources = [check.FunctionArn],
        }));
        service.AddLifecycleHook(new DeploymentLifecycleLambdaTarget(check, "ApiReleaseCheckHook", new DeploymentLifecycleLambdaTargetProps
        {
            LifecycleStages = [DeploymentLifecycleStage.POST_TEST_TRAFFIC_SHIFT],
            Role = invoke,
        }));

        var distribution = new CloudFrontDistribution(this, "ApiDistribution", new DistributionProps
        {
            Comment = $"{environment.Prefix} API",
            PriceClass = PriceClass.PRICE_CLASS_100,
            DefaultBehavior = new BehaviorOptions
            {
                Origin = VpcOriginFor.WithApplicationLoadBalancer(loadBalancer, new VpcOriginWithEndpointProps
                {
                    ProtocolPolicy = OriginProtocolPolicy.HTTP_ONLY,
                    HttpPort = 80,
                }),
                ViewerProtocolPolicy = ViewerProtocolPolicy.HTTPS_ONLY,
                AllowedMethods = AllowedMethods.ALLOW_ALL,
                CachePolicy = CachePolicy.CACHING_DISABLED, // an API: every response is per caller
                OriginRequestPolicy = OriginRequestPolicy.ALL_VIEWER_EXCEPT_HOST_HEADER,
            },
        });

        Guardrails.Acknowledge(loadBalancer, "ELB2", "No access logs: a staging environment destroyed after each session; the "
            + "load balancer's CloudWatch metrics drive the rollback alarms.");
        Guardrails.Acknowledge(distribution, "CFR1", "No geo restriction: the API serves wherever its users are.");
        Guardrails.Acknowledge(distribution, "CFR2", "No WAF: the API has its own rate limiting and authentication, and WAF bills "
            + "per web ACL and rule for an environment that lives for a session.");
        Guardrails.Acknowledge(distribution, "CFR3", "No access logs: the API logs every request itself, with traces.");
        Guardrails.Acknowledge(distribution, "CFR4", "The default *.cloudfront.net certificate can't set a minimum TLS version; a "
            + "custom domain and certificate would (ADR-0019).");
        Guardrails.Acknowledge(check.Role!, "IAM4[Policy::arn:<AWS::Partition>:iam::aws:policy/service-role/AWSLambdaBasicExecutionRole]",
            "The release check writes its own logs only.");
        Guardrails.Acknowledge(check.Role!, "IAM4[Policy::arn:<AWS::Partition>:iam::aws:policy/service-role/AWSLambdaVPCAccessExecutionRole]",
            "A Lambda in a VPC needs it to create and remove its network interfaces.");
        Guardrails.Acknowledge(check, "L1", "Python 3.15 is the latest runtime; the rule can lag behind new ones.");
        Guardrails.Acknowledge(service, "IAM4[Policy::arn:<AWS::Partition>:iam::aws:policy/AmazonECSInfrastructureRolePolicyForLoadBalancers]",
            "ECS blue/green requires this managed policy to move the listener rules between target groups.");

        Api = service;
        return $"https://{distribution.DistributionDomainName}";
    }

    private const string ReleaseCheckSource = """
        import json
        import os
        import urllib.request

        BASE = os.environ["TEST_URL"]


        def status(path, headers=None):
            request = urllib.request.Request(BASE + path, headers=headers or {})
            with urllib.request.urlopen(request, timeout=5) as response:
                return response.status


        def handler(event, context):
            try:
                ready = status("/ready")
                catalogue = status("/v1/developments?pageSize=1", {"X-Tenant-Id": os.environ["TENANT_ID"]})
            except Exception as error:  # urlopen raises on 4xx and 5xx too
                print(json.dumps({"result": "FAILED", "error": str(error)}))
                return {"hookStatus": "FAILED"}
            result = "SUCCEEDED" if ready == 200 and catalogue == 200 else "FAILED"
            print(json.dumps({"result": result, "ready": ready, "catalogue": catalogue}))
            return {"hookStatus": result}
        """;

    private LogGroup LogGroup(HomeBuildEnvironment environment, string name) => new(this, $"{name}Logs", new LogGroupProps
    {
        LogGroupName = $"/ecs/{environment.ResourceName(name)}",
        Retention = RetentionDays.ONE_WEEK,
        RemovalPolicy = RemovalPolicy.DESTROY,
    });
}