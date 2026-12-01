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
        ["HomeBuild.Api"] = ["HomeBuild.Domain", "HomeBuild.Payments.Core"],
        ["HomeBuild.Web"] = [],
    };

    // Assemblies may also show what an allowed reference brings with it (Infrastructure uses Domain's types through Core).
    private static readonly Dictionary<string, string[]> AlsoAllowedInAssembly = new()
    {
        ["HomeBuild.Payments.Infrastructure"] = ["HomeBuild.Domain"],
    };

    public static TheoryData<string> Projects => [.. Allowed.Keys];

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HomeBuild.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("HomeBuild.slnx not found.");
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void Assembly_references_only_allowed_projects(string project)
    {
        var referenced = Assembly.Load(project).GetReferencedAssemblies()
            .Select(a => a.Name!).Where(n => n.StartsWith("HomeBuild.", StringComparison.Ordinal)).ToList();
        var allowed = Allowed[project].Concat(AlsoAllowedInAssembly.GetValueOrDefault(project, [])).ToHashSet();

        var forbidden = referenced.Where(r => !allowed.Contains(r)).ToList();
        Assert.True(forbidden.Count == 0, $"{project}.dll references {string.Join(", ", forbidden)}; allowed: {string.Join(", ", allowed)}.");
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void Project_file_references_only_allowed_projects(string project)
    {
        var file = Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), project + ".csproj", SearchOption.AllDirectories).Single();
        var references = XDocument.Load(file).Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/'))).ToList();

        var forbidden = references.Where(r => !Allowed[project].Contains(r)).ToList();
        Assert.True(forbidden.Count == 0, $"{Path.GetFileName(file)} has a ProjectReference to {string.Join(", ", forbidden)}; allowed: {string.Join(", ", Allowed[project])}.");
    }

    [Fact]
    public void Payments_core_references_only_the_domain_and_the_base_library()
    {
        var others = typeof(HomeBuild.Payments.PayDeposit).Assembly.GetReferencedAssemblies().Select(a => a.Name!)
            .Where(n => n != "HomeBuild.Domain" && n != "System.Runtime" && !n.StartsWith("System.", StringComparison.Ordinal) && n != "netstandard")
            .ToList();
        Assert.Empty(others);
    }
}
