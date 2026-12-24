using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

using Amazon.CDK;
using Amazon.CDK.Assertions;
using Amazon.CDK.AWS.EC2;

using Infra;

namespace HomeBuild.Infra.Tests;

/// <summary>One stack as plain data: its name, its template's resources and the logical IDs CloudFormation can tag.</summary>
internal sealed record SynthesisedStack(string Name, JsonObject Resources, IReadOnlyList<string> TaggableIds);

/// <summary>
/// Synthesises each environment once, in memory, as <c>cdk synth</c> would, without AWS credentials or the built Lambda zip
/// (the notifications function gets an empty placeholder zip, which is enough for a template).
/// </summary>
/// <remarks>
/// The CDK runs in one Node.js child process per test process (jsii), over a single pipe that isn't safe for concurrent
/// calls: parallel tests that each synthesise break it ("Unexpected error communicating with jsii-runtime"). So every jsii
/// call happens here, in order, inside one thread-safe <see cref="Lazy{T}"/>, and the tests read plain .NET data.
/// </remarks>
internal static class Synthesis
{
    private const string Account = "111122223333";

    private static readonly Lazy<Results> All = new(SynthesiseAll, LazyThreadSafetyMode.ExecutionAndPublication);

    public static IReadOnlyList<SynthesisedStack> Of(HomeBuildEnvironment environment) =>
        environment.IsDev ? All.Value.Dev
        : environment == HomeBuildEnvironment.Production ? All.Value.Production
        : All.Value.Staging;

    /// <summary>What synthesis reported for staging with a NAT gateway added to its network stack.</summary>
    public static string WithNatGateway => All.Value.NatGatewayFailure;

    private sealed record Results(
        IReadOnlyList<SynthesisedStack> Dev, IReadOnlyList<SynthesisedStack> Staging, IReadOnlyList<SynthesisedStack> Production,
        string NatGatewayFailure);

    private static Results SynthesiseAll()
    {
        var root = RepositoryRoot();
        var dev = Read(NewApp(root, HomeBuildEnvironment.Dev).App);
        var staging = Read(NewApp(root, HomeBuildEnvironment.Staging).App);
        var production = Read(NewApp(root, HomeBuildEnvironment.Production).App);

        var (app, stacks) = NewApp(root, HomeBuildEnvironment.Staging);
        _ = new CfnNatGateway(stacks.Network!, "Nat", new CfnNatGatewayProps { SubnetId = "subnet-12345678" });
        string failure;
        try
        {
            _ = app.Synth();
            failure = "";
        }
#pragma warning disable CA1031 // Any synthesis failure is the result under test; its message is asserted.
        catch (Exception e)
#pragma warning restore CA1031
        {
            // The report names each violation; the exception only points to the report file.
            var report = Path.Combine(app.Outdir, "validation-report.json");
            failure = e.Message + (File.Exists(report) ? File.ReadAllText(report) : "");
        }

        return new Results(dev, staging, production, failure);
    }

    private static (App App, HomeBuildStacks Stacks) NewApp(string root, HomeBuildEnvironment environment)
    {
        var app = new App(new AppProps { Outdir = Directory.CreateTempSubdirectory("homebuild-cdk-out").FullName });
        return (app, HomeBuildStacks.Create(app, Account, $"homebuild-test-{environment.Name}", root, environment));
    }

    private static List<SynthesisedStack> Read(App app)
    {
        // Synthesising the whole app first runs the guardrail aspects and cdk-nag: any error throws here.
        _ = app.Synth();
        return app.Node.Children.OfType<Stack>().Select(stack =>
        {
            var json = JsonSerializer.Serialize(Template.FromStack(stack).ToJSON());
            var resources = JsonNode.Parse(json)!["Resources"]!.AsObject();
            // TagManager.IsTaggable misses resources CDK writes as raw CfnResource (custom resource providers' functions and
            // roles), so those types are checked too.
            string[] alwaysTaggable = ["AWS::Lambda::Function", "AWS::IAM::Role"];
            var taggable = stack.Node.FindAll().OfType<CfnResource>()
                .Where(r => TagManager.IsTaggable(r) || alwaysTaggable.Contains(r.CfnResourceType))
                .Select(stack.GetLogicalId).Distinct().ToList();
            return new SynthesisedStack(stack.StackName, resources, taggable);
        }).ToList();
    }

    /// <summary>A temporary repository root with the real infra/cdk.json (the factory reads its context) and a placeholder zip.</summary>
    private static string RepositoryRoot()
    {
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(repository.FullName, "HomeBuild.slnx")))
        {
            repository = repository.Parent ?? throw new InvalidOperationException("HomeBuild.slnx not found above the test output.");
        }

        var root = Directory.CreateTempSubdirectory("homebuild-infra-tests").FullName;
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        File.Copy(Path.Combine(repository.FullName, "infra", "cdk.json"), Path.Combine(root, "infra", "cdk.json"));
        Directory.CreateDirectory(Path.Combine(root, "artifacts"));
        using var zip = ZipFile.Open(Path.Combine(root, "artifacts", "notifications-lambda.zip"), ZipArchiveMode.Create);
        _ = zip.CreateEntry("placeholder.txt");
        return root;
    }
}