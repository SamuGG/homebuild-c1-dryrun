using System.Text.Json;

using Amazon.CDK;

namespace Infra;

/// <summary>
/// C11 Lab 4: the one place the stacks are defined. The CDK app (Program.cs) and the Aspire AppHost both call
/// <see cref="Create"/>, so the AppHost deploys exactly what <c>cdk deploy</c> would: same stack names, construct IDs,
/// tags, context and account. Anything that differs would be an update or a second stack.
/// </summary>
public sealed record HomeBuildStacks(
    IdentityStack Identity,
    StorageStack Storage,
    MessagingStack Messaging,
    SchedulingStack Scheduling,
    NotificationsStack Notifications)
{
    public static HomeBuildStacks Create(App app, string? account, string domainPrefix, string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(app);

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

        Tags.Of(app).Add("project", "homebuild");
        Tags.Of(app).Add("lab", "c09");
        var env = new Amazon.CDK.Environment { Account = account, Region = "eu-west-2" };

        var identity = new IdentityStack(app, "HomeBuild-Identity", new StackProps { Env = env }, domainPrefix);
        // C5 Lab 7. Dry run on a shared account: deployed as HomeBuild-Storage-C5 (an older HomeBuild-Storage exists).
        var storage = new StorageStack(app, "HomeBuild-Storage-C5", new StackProps { Env = env }, webOrigins: ["http://localhost:5266"]);
        var messaging = new MessagingStack(app, "HomeBuild-Messaging", new StackProps { Env = env }, storage.Bucket.BucketName);
        var scheduling = new SchedulingStack(app, "HomeBuild-Scheduling", new StackProps { Env = env }, messaging.ApiRole);
        var notifications = new NotificationsStack(app, "HomeBuild-Notifications", new StackProps { Env = env },
            messaging.Notifications, messaging.ApiRole, storage.Bucket.BucketName,
            Path.Combine(repositoryRoot, "artifacts", "notifications-lambda.zip"));
        return new HomeBuildStacks(identity, storage, messaging, scheduling, notifications);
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