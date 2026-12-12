namespace Infra;

/// <summary>
/// C12 Lab 1: which copy of HomeBuild a synthesis describes, chosen by context (<c>-c env=staging</c>), never by editing
/// code. Dev keeps every name it had before C12, so nothing deployed is renamed or replaced; any other environment puts
/// its name in every stack and resource name, so it can live beside dev in the same account.
/// </summary>
public sealed record HomeBuildEnvironment
{
    public static readonly HomeBuildEnvironment Dev = new("dev");
    public static readonly HomeBuildEnvironment Staging = new("staging");

    private HomeBuildEnvironment(string name) => Name = name;

    public string Name { get; }

    public bool IsDev => Name == Dev.Name;

    /// <summary>The start of every physical name: <c>homebuild</c> for dev, <c>homebuild-staging</c> for staging.</summary>
    public string Prefix => IsDev ? "homebuild" : $"homebuild-{Name}";

    /// <summary>A physical resource name such as <c>homebuild-events</c> or <c>homebuild-staging-events</c>.</summary>
    public string ResourceName(string name) => $"{Prefix}-{name}";

    /// <summary>A stack name such as <c>HomeBuild-Messaging</c> or <c>HomeBuild-staging-Messaging</c>.</summary>
    public string StackName(string part) => IsDev ? $"HomeBuild-{part}" : $"HomeBuild-{Name}-{part}";

    /// <summary>C5 Lab 7, dry run on a shared account: dev's storage stack is HomeBuild-Storage-C5 (an older HomeBuild-Storage exists).</summary>
    public string StorageStackName => IsDev ? "HomeBuild-Storage-C5" : StackName("Storage");

    /// <summary>The environment named by context; dev when the context has none.</summary>
    public static HomeBuildEnvironment FromContext(object? value) => value switch
    {
        null => Dev,
        "dev" => Dev,
        "staging" => Staging,
        _ => throw new ArgumentException($"Unknown environment '{value}': use -c env=dev or -c env=staging.", nameof(value)),
    };
}