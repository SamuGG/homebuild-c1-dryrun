using Amazon.CDK;
using Amazon.CDK.AWS.ECR;

using Constructs;

namespace Infra;

/// <summary>
/// C12 Lab 3: one ECR repository per image (scan on push, the last 10 images kept). Its own stack, deployed before
/// Compute, because images are pushed (scripts/push-images.sh) before any service can run them.
/// </summary>
#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class RegistryStack : Stack
#pragma warning restore CA1711
{
    public static readonly string[] Images = ["api", "web", "workers", "migrations"];

    public RegistryStack(Construct scope, string id, IStackProps props, HomeBuildEnvironment environment) : base(scope, id, props)
    {
        ArgumentNullException.ThrowIfNull(environment);
        Repositories = Images.ToDictionary(image => image, image => (IRepository)new Repository(this, image, new RepositoryProps
        {
            RepositoryName = environment.ResourceName(image),
            ImageScanOnPush = true,
            ImageTagMutability = TagMutability.MUTABLE, // "latest" moves with each push; services pin the git SHA
            LifecycleRules = [new LifecycleRule { Description = "Keep the last 10 images", MaxImageCount = 10 }],
            // Teardown leaves nothing behind (Lab 6): destroying the stack deletes the images too.
            RemovalPolicy = RemovalPolicy.DESTROY,
            EmptyOnDelete = true,
        }));
    }

    public IReadOnlyDictionary<string, IRepository> Repositories { get; }
}