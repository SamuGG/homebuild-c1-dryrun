namespace Infra;

/// <summary>
/// Which copy of HomeBuild a synthesis describes, chosen by context (<c>-c env=staging</c>), never by editing
/// code. Dev keeps its original names, so nothing deployed is renamed or replaced; any other environment puts
/// its name in every stack and resource name, so it can live beside dev in the same account.
/// </summary>
public sealed record HomeBuildEnvironment
{
    public static readonly HomeBuildEnvironment Dev = new("dev");
    public static readonly HomeBuildEnvironment Staging = new("staging");
    public static readonly HomeBuildEnvironment Production = new("production");

    private HomeBuildEnvironment(string name) => Name = name;

    public string Name { get; }

    public bool IsDev => Name == Dev.Name;

    /// <summary>
    /// The share of new traces a deployed app records (docs/operations.md). Staging keeps everything, because its traffic is
    /// a few test requests; production would pay for thousands of traces that all look the same.
    /// </summary>
    public double TraceSampleRatio => Name == Production.Name ? 0.1 : 1;

    /// <summary>The start of every physical name: <c>homebuild</c> for dev, <c>homebuild-staging</c> for staging, and so on.</summary>
    public string Prefix => IsDev ? "homebuild" : $"homebuild-{Name}";

    /// <summary>A physical resource name such as <c>homebuild-events</c> or <c>homebuild-staging-events</c>.</summary>
    public string ResourceName(string name) => $"{Prefix}-{name}";

    /// <summary>A stack name such as <c>HomeBuild-Messaging</c> or <c>HomeBuild-staging-Messaging</c>.</summary>
    public string StackName(string part) => IsDev ? $"HomeBuild-{part}" : $"HomeBuild-{Name}-{part}";

    /// <summary>Dev's storage stack is HomeBuild-Storage-C5 (an older HomeBuild-Storage exists).</summary>
    public string StorageStackName => IsDev ? "HomeBuild-Storage-C5" : StackName("Storage");

    /// <summary>The environment named by context; dev when the context has none.</summary>
    public static HomeBuildEnvironment FromContext(object? value) => value switch
    {
        null => Dev,
        "dev" => Dev,
        "staging" => Staging,
        "production" => Production,
        _ => throw new ArgumentException($"Unknown environment '{value}': use -c env=dev, staging or production.", nameof(value)),
    };
}