using System.Reflection;
using System.Xml.Linq;

namespace HomeBuild.Architecture.Tests;

/// <summary>
/// C6 Lab 4: which HomeBuild projects may reference which. Checked twice: the compiled assembly (what the code uses) and the
/// project file (what the build references: the compiler drops unused references, so only the project file shows them).
/// </summary>
public sealed class ReferenceTests
{
    // Project → the HomeBuild projects it may reference directly.
    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["HomeBuild.Domain"] = [],
        ["HomeBuild.Payments.Core"] = ["HomeBuild.Domain"],
        ["HomeBuild.Payments.Infrastructure"] = ["HomeBuild.Payments.Core"],
        // C7 Lab 6: the API hosts Payments, so as composition root it references the adapters too.
        // C11 Lab 3: the API, web app and workers each take ServiceDefaults (telemetry, health, resilience); it references nothing.
        ["HomeBuild.Api"] = ["HomeBuild.Domain", "HomeBuild.Messaging", "HomeBuild.Messaging.Contracts", "HomeBuild.Payments.Core", "HomeBuild.Payments.Infrastructure", "HomeBuild.ServiceDefaults"],
        // C9 Lab 2: message contracts are plain values, readable by any process without the publisher's assembly.
        ["HomeBuild.Messaging.Contracts"] = [],
        // C9 Lab 3: the outbox, relay and queues, shared by the API and the worker host, which can't reference the API.
        ["HomeBuild.Messaging"] = ["HomeBuild.Messaging.Contracts"],
        ["HomeBuild.Workers"] = ["HomeBuild.Messaging", "HomeBuild.Messaging.Contracts", "HomeBuild.ServiceDefaults"],
        ["HomeBuild.Web"] = ["HomeBuild.ServiceDefaults"],
        ["HomeBuild.ServiceDefaults"] = [],
    };

    // Assemblies may also show what an allowed reference brings with it (Infrastructure uses Domain's types through Core).
    private static readonly Dictionary<string, string[]> AlsoAllowedInAssembly = new()
    {
        ["HomeBuild.Payments.Infrastructure"] = ["HomeBuild.Domain"],
    };

    public static IEnumerable<string> Projects() => Allowed.Keys;

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HomeBuild.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("HomeBuild.slnx not found.");
    }

    [Test]
    [MethodDataSource(nameof(Projects))]
    public async Task Assembly_references_only_allowed_projects(string project)
    {
        var referenced = System.Reflection.Assembly.Load(project).GetReferencedAssemblies()
            .Select(a => a.Name!).Where(n => n.StartsWith("HomeBuild.", StringComparison.Ordinal)).ToList();
        var allowed = Allowed[project].Concat(AlsoAllowedInAssembly.GetValueOrDefault(project, [])).ToHashSet();

        var forbidden = referenced.Where(r => !allowed.Contains(r)).ToList();
        await Assert.That(forbidden).IsEmpty().Because($"{project}.dll references {string.Join(", ", forbidden)}; allowed: {string.Join(", ", allowed)}.");
    }

    [Test]
    [MethodDataSource(nameof(Projects))]
    public async Task Project_file_references_only_allowed_projects(string project)
    {
        var file = Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), project + ".csproj", SearchOption.AllDirectories).Single();
        var references = XDocument.Load(file).Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/'))).ToList();

        var forbidden = references.Where(r => !Allowed[project].Contains(r)).ToList();
        await Assert.That(forbidden).IsEmpty().Because($"{Path.GetFileName(file)} has a ProjectReference to {string.Join(", ", forbidden)}; allowed: {string.Join(", ", Allowed[project])}.");
    }

    [Test]
    public async Task Payments_core_references_only_the_domain_and_the_base_library()
    {
        var others = typeof(HomeBuild.Payments.PayDeposit).Assembly.GetReferencedAssemblies().Select(a => a.Name!)
            .Where(n => n != "HomeBuild.Domain" && n != "System.Runtime" && !n.StartsWith("System.", StringComparison.Ordinal) && n != "netstandard")
            .ToList();
        await Assert.That(others).IsEmpty()
            .Because("the dependency rule: HomeBuild.Payments.Core references only HomeBuild.Domain and the base library; EF Core and other adapters belong in HomeBuild.Payments.Infrastructure");
    }
}