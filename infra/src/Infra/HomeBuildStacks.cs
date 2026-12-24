using System.Text.Json;

using Amazon.CDK;

namespace Infra;

/// <summary>
/// The one place the stacks are defined. The CDK app (Program.cs) and the Aspire AppHost both call
/// <c>Create</c>, so the AppHost deploys exactly what <c>cdk deploy</c> would: same stack names, construct IDs,
/// tags, context and account. Anything that differs would be an update or a second stack.
/// </summary>
public sealed record HomeBuildStacks(
    IdentityStack Identity,
    StorageStack Storage,
    MessagingStack Messaging,
    SchedulingStack Scheduling,
    NotificationsStack Notifications,
    NetworkStack? Network,
    DataStack? Data,
    RegistryStack? Registry,
    OperationsStack? Operations,
    ComputeStack? Compute)
{
    /// <summary>Dev's stacks, as the AppHost deploys them: the AppHost keeps using dev, never staging.</summary>
    public static HomeBuildStacks Create(App app, string? account, string domainPrefix, string repositoryRoot) =>
        Create(app, account, domainPrefix, repositoryRoot, HomeBuildEnvironment.Dev);

    /// <param name="imageTag">The git SHA of the images Compute runs (<c>-c imageTag=…</c>).</param>
    public static HomeBuildStacks Create(App app, string? account, string domainPrefix, string repositoryRoot,
        HomeBuildEnvironment environment, string imageTag = "latest")
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(environment);

        // The CDK CLI reads cdk.json's context (feature flags) into the app; Aspire's App starts empty, so copy it.
        // Context can only be set before the first stack is added, and the CLI's own values win.
        using var cdkJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(repositoryRoot, "infra", "cdk.json")));
        foreach (var setting in cdkJson.RootElement.GetProperty("context").EnumerateObject())
        {
            if (app.Node.TryGetContext(setting.Name) is null)
            {
                app.Node.SetContext(setting.Name, ToContextValue(setting.Value));
            }
        }

        // The CLI also turns on version reporting (the CDKMetadata resource); without it every stack loses that resource.
        if (app.Node.TryGetContext("aws:cdk:version-reporting") is null)
        {
            app.Node.SetContext("aws:cdk:version-reporting", true);
        }

        Guardrails.Apply(app);
        Tags.Of(app).Add("project", "homebuild");
        Tags.Of(app).Add("env", environment.Name);
        // Dev's resources carry lab=c09; changing it would update every one of them.
        Tags.Of(app).Add("lab", environment.IsDev ? "c09" : environment == HomeBuildEnvironment.Production ? "c13" : "c12");
        var env = new Amazon.CDK.Environment { Account = account, Region = "eu-west-2" };
        StackProps Props() => new() { Env = env };

        // The web app's address. Dev's runs on this machine; a deployed copy's comes from Express Mode once the
        // service exists, so it is recorded in cdk.json (homebuild:webUrl:<env>) after the first deploy.
        var webUrl = environment.IsDev
            ? "http://localhost:5266"
            : app.Node.TryGetContext($"homebuild:webUrl:{environment.Name}") as string ?? "http://localhost:5266";
        var identity = new IdentityStack(app, environment.StackName("Identity"), Props(), domainPrefix, environment, webUrl);
        // Dry run on a shared account: dev is deployed as HomeBuild-Storage-C5 (an older HomeBuild-Storage exists).
        var storage = new StorageStack(app, environment.IsDev ? "HomeBuild-Storage-C5" : environment.StackName("Storage"), Props(),
            webOrigins: [webUrl], environment);
        var messaging = new MessagingStack(app, environment.StackName("Messaging"), Props(), storage.Bucket.BucketName, environment);
        var scheduling = new SchedulingStack(app, environment.StackName("Scheduling"), Props(), messaging.ApiRole, environment);
        var notifications = new NotificationsStack(app, environment.StackName("Notifications"), Props(),
            messaging.Notifications, messaging.ApiRole, storage.Bucket.BucketName,
            Path.Combine(repositoryRoot, "artifacts", "notifications-lambda.zip"), environment);

        // What only a deployed environment needs (dev's apps run on this machine): network and database.
        NetworkStack? network = null;
        DataStack? data = null;
        RegistryStack? registry = null;
        OperationsStack? operations = null;
        ComputeStack? compute = null;
        if (!environment.IsDev)
        {
            network = new NetworkStack(app, environment.StackName("Network"), Props(), environment);
            data = new DataStack(app, environment.StackName("Data"), Props(), network, environment);
            registry = new RegistryStack(app, environment.StackName("Registry"), Props(), environment);
            // Account-wide CI identity, owned by the staging app only, so dev's and production's stacks never change it.
            if (environment == HomeBuildEnvironment.Staging)
            {
                _ = new CiStack(app, "HomeBuild-CI", Props());
            }
            // Deployed and run by scripts/deploy.sh before Compute.
            _ = new MigrationsStack(app, environment.StackName("Migrations"), Props(), environment, network, data, registry, imageTag);
            // Created by hand before Compute, whose error-rate alarm sends to its topic (docs/deploy.md).
            operations = new OperationsStack(app, environment.StackName("Operations"), Props(), environment,
                [.. messaging.DeadLetterQueues, scheduling.DeadLetterQueue]);
            compute = new ComputeStack(app, environment.StackName("Compute"), Props(), environment, network, data, registry, imageTag,
                identity, storage, messaging, scheduling, operations, webUrl);
        }

        return new HomeBuildStacks(identity, storage, messaging, scheduling, notifications, network, data, registry, operations, compute);
    }

    private static object ToContextValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.Array => value.EnumerateArray().Select(ToContextValue).ToArray(),
        JsonValueKind.Object => value.EnumerateObject().ToDictionary(p => p.Name, p => ToContextValue(p.Value)),
        _ => throw new NotSupportedException($"cdk.json context value of kind {value.ValueKind}"),
    };
}