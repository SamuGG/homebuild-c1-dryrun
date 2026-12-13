// C11 Lab 3: one command runs HomeBuild locally. PostgreSQL replaces C3's compose.yaml; the apps connect as homebuild_app
// (row-level security applies), never as the superuser WithReference(database) would give them.
using Amazon;
using Amazon.CDK;
using Amazon.Runtime.CredentialManagement;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;

using Infra;

var builder = DistributedApplication.CreateBuilder(args);

// C12 Lab 6, read only: the AWS CDK deployment environment (preview), so `publish` writes a CDK app beside our own
// stacks for comparison. Never deployed: staging is the hand-written CDK in infra/.
if (builder.ExecutionContext.IsPublishMode)
{
#pragma warning disable ASPIREAWSPUBLISHERS001 // the AWS publish API is a preview; used here for a read-only comparison
    builder.AddAWSCDKEnvironment("HomeBuild-AspirePreview", Aspire.Hosting.AWS.Deployment.CDKDefaultsProviderFactory.Preview_V1);
#pragma warning restore ASPIREAWSPUBLISHERS001
}

// The app role's password: an AppHost secret in Aspire's secret store (`dotnet aspire secret set Parameters:app-password`),
// passed to migrations and the apps.
var appPassword = builder.AddParameter("app-password", secret: true);

// The superuser's password and host port are fixed so the owner connection the journeys' helpers need
// (HOMEBUILD_E2E_OWNER_CONNECTION, docs/testing.md) is stable: port 5432, and the password Aspire keeps in its own secret
// store (`dotnet aspire secret get Parameters:postgres-password`; Aspire 17 reads that store, not dotnet user-secrets).
// Local volumes: only homebuild-pgdata and homebuild-valkeydata are current. Retired, don't reuse:
// homebuild_pgdata (C3-C10 docker compose) and homebuild-pgdata-aspire / homebuild-valkey-aspire (before C3).
var postgresPassword = builder.AddParameter("postgres-password", secret: true);
var postgres = builder.AddPostgres("postgres", password: postgresPassword, port: 5432)
    .WithImageTag("19") // as C10's compose.yaml
    .WithDataVolume("homebuild-pgdata")
    .WithLifetime(ContainerLifetime.Persistent);
var database = postgres.AddDatabase("homebuild");

// Valkey joins now and stays unused until C16.
builder.AddValkey("valkey")
    .WithDataVolume("homebuild-valkeydata")
    .WithLifetime(ContainerLifetime.Persistent);

var endpoint = postgres.Resource.PrimaryEndpoint;
var appConnection = ReferenceExpression.Create(
    $"Host={endpoint.Property(EndpointProperty.Host)};Port={endpoint.Property(EndpointProperty.Port)};Database=homebuild;Username=homebuild_app;Password={appPassword}");

// C11 Lab 4: the dev AWS resources. The AppHost deploys its own synthesis of each stack as soon as it starts, so the
// stacks come from the CDK app's own factory (HomeBuildStacks) with the same names, context, tags and account.
// `--synth-only` writes that synthesis to cdk.out and exits, for `npx cdk diff --app` before any `aspire run`.
const string awsProfile = "claude";
var awsRegion = RegionEndpoint.EUWest2;
var awsConfig = builder.AddAWSSDKConfig().WithProfile(awsProfile).WithRegion(awsRegion);
var repositoryRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
var domainPrefix = builder.Configuration["Parameters:cognito-domain-prefix"]
    ?? throw new InvalidOperationException("Set Parameters:cognito-domain-prefix (the -c domainPrefix the stacks were deployed with)");
var awsAccount = await AwsAccountAsync();
HomeBuildStacks? stacks = null;
HomeBuildStacks Stacks(Constructs.Construct scope) =>
    stacks ??= HomeBuildStacks.Create((App)scope, awsAccount, domainPrefix, repositoryRoot);

// In deployment order (Messaging reads Scheduling's and Storage's outputs). Every value a project needs is a CfnOutput,
// mapped below to the project's own setting name; WithReference(stack) would put them under AWS:Resources instead.
var identity = builder.AddAWSCDKStack("HomeBuild-Identity", scope => Stacks(scope).Identity).WithReference(awsConfig);
var storage = builder.AddAWSCDKStack("HomeBuild-Storage-C5", scope => Stacks(scope).Storage).WithReference(awsConfig);
var scheduling = builder.AddAWSCDKStack("HomeBuild-Scheduling", scope => Stacks(scope).Scheduling).WithReference(awsConfig);
var messaging = builder.AddAWSCDKStack("HomeBuild-Messaging", scope => Stacks(scope).Messaging).WithReference(awsConfig);
var notifications = builder.AddAWSCDKStack("HomeBuild-Notifications", scope => Stacks(scope).Notifications)
    .WithReference(awsConfig);

if (args.Contains("--synth-only"))
{
    var assembly = ((App)identity.Resource.Stack.Node.Root).Synth();
    Console.WriteLine($"Synthesized {assembly.Stacks.Length} stack(s) to {assembly.Directory}");
    return;
}

// C3's bundles, built for this machine, applied as the owner before anything connects.
var migrations = builder.AddExecutable("migrations", "bash", "../..", "scripts/migrate-local.sh")
    .WithEnvironment("OWNER_CONNECTION", database.Resource.ConnectionStringExpression)
    .WithEnvironment("APP_PASSWORD", appPassword)
    .WaitFor(database);

// Ports earlier courses depend on are pinned here, not left to the launch profiles: the API on 5080 (the web app's
// Api:BaseUrl, stripe listen), the web app on 5266 (Cognito's callback, C5's CORS origin, C8's Payments:WebBaseUrl).
// C11 Lab 5: the dashboard's health state comes from liveness, as an orchestrator's restarts would.
var api = builder.AddDotnetProject("api", "../HomeBuild.Api/HomeBuild.Api.csproj")
    .WithEndpoint("http", e => e.Port = 5080)
    .WithHttpHealthCheck("/alive")
    .WithEnvironment("ConnectionStrings__HomeBuild", appConnection)
    // Cognito (C4): the authority and every client allowed to call the API (the web app and C4's homebuild-dev-tools,
    // which Bruno's sign-in uses), or signed-in calls from the missing client are a 401.
    .WithEnvironment("Cognito__Issuer", identity.GetOutput("Issuer"))
    .WithEnvironment("Cognito__AllowedClientIds__0", identity.GetOutput("WebClientId"))
    .WithEnvironment("Cognito__AllowedClientIds__1", identity.GetOutput("DevToolsClientId"))
    .WithReference(awsConfig)
    .WithEnvironment("Messaging__TopicArn", messaging.GetOutput("TopicArn"))
    .WithEnvironment("Messaging__RoleArn", messaging.GetOutput("ApiRoleArn"))
    .WithEnvironment("Messaging__PaymentsQueueUrl", messaging.GetOutput("PaymentsQueueUrl"))
    .WithEnvironment("Messaging__ExtrasQueueUrl", messaging.GetOutput("ExtrasQueueUrl"))
    .WithEnvironment("Storage__BucketName", storage.GetOutput("BucketName"))
    .WithEnvironment("Storage__UploadRoleArn", storage.GetOutput("UploadRoleArn"))
    .WithEnvironment("Scheduling__QueueUrl", scheduling.GetOutput("ScheduledQueueUrl"))
    .WithEnvironment("Scheduling__QueueArn", scheduling.GetOutput("ScheduledQueueArn"))
    .WithEnvironment("Scheduling__SchedulerRoleArn", scheduling.GetOutput("SchedulerRoleArn"))
    .WaitFor(identity).WaitFor(storage).WaitFor(scheduling).WaitFor(messaging).WaitFor(notifications)
    .WaitForCompletion(migrations);

// The http launch profile: the default profile adds https://localhost:7088, UseHttpsRedirection then sends sign-in
// there, and Cognito rejects that callback (redirect_mismatch). Cognito allows only http://localhost:5266/signin-oidc.
builder.AddDotnetProject("web", "../HomeBuild.Web/HomeBuild.Web.csproj", o => o.LaunchProfileName = "http")
    .WithEndpoint("http", e => e.Port = 5266)
    .WithHttpHealthCheck("/alive")
    .WithEnvironment("Api__BaseUrl", ReferenceExpression.Create($"{api.GetEndpoint("http")}/"))
    .WithEnvironment("Cognito__Issuer", identity.GetOutput("Issuer"))
    .WithEnvironment("Cognito__Domain", identity.GetOutput("ManagedLoginDomain"))
    .WithEnvironment("Cognito__ClientId", identity.GetOutput("WebClientId"))
    .WaitFor(api);

builder.AddDotnetProject("workers", "../HomeBuild.Workers/HomeBuild.Workers.csproj")
    .WithHttpEndpoint()
    .WithHttpHealthCheck("/alive")
    // No launch profile, so nothing else makes it Development like the API and web app (it ran as Production).
    .WithEnvironment("DOTNET_ENVIRONMENT", "Development")
    .WithEnvironment("ConnectionStrings__HomeBuild", appConnection)
    .WithReference(awsConfig)
    .WithEnvironment("Messaging__TopicArn", messaging.GetOutput("TopicArn"))
    .WithEnvironment("Messaging__RoleArn", messaging.GetOutput("ContractsWorkerRoleArn"))
    .WithEnvironment("Contracts__RoleArn", messaging.GetOutput("ContractsWorkerRoleArn"))
    .WithEnvironment("Contracts__QueueUrl", messaging.GetOutput("ContractsQueueUrl"))
    .WithEnvironment("Contracts__BucketName", storage.GetOutput("BucketName"))
    .WaitFor(storage).WaitFor(messaging)
    .WaitForCompletion(migrations);

builder.Build().Run();

// The account the CDK CLI passes as CDK_DEFAULT_ACCOUNT: stacks synthesized without it differ from the deployed ones.
async Task<string> AwsAccountAsync()
{
    if (!new CredentialProfileStoreChain().TryGetAWSCredentials(awsProfile, out var credentials))
    {
        throw new InvalidOperationException($"AWS profile '{awsProfile}' not found");
    }

    using var sts = new AmazonSecurityTokenServiceClient(credentials, awsRegion);
    return (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
}