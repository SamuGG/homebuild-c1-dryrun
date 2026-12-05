using System.Reflection;
using System.Text.RegularExpressions;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C7 Lab 7: docs/architecture/components.md shows exactly the API's modules. A module is a <c>{Name}Module</c> class in
/// <c>HomeBuild.Api.Modules.{Name}</c> with a <c>Name</c> constant; its box in the diagram's <c>modules</c> subgraph has that ID.
/// </summary>
public sealed partial class ModuleDiagramTests
{
    private const string ModulesNamespace = "HomeBuild.Api.Modules.";

    private static readonly IReadOnlyList<Type> ModuleClasses = [.. typeof(Program).Assembly.GetTypes()
        .Where(t => t.Namespace?.StartsWith(ModulesNamespace, StringComparison.Ordinal) == true
            && t.Namespace.Count(c => c == '.') == 3 && t.Name == $"{t.Namespace[ModulesNamespace.Length..]}Module")];

    [Test]
    public async Task Every_module_class_has_a_Name_constant_matching_its_namespace()
    {
        var mismatched = ModuleClasses
            .Select(t => (Type: t, Name: t.GetField("Name", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() as string))
            .Where(m => m.Name != m.Type.Namespace![ModulesNamespace.Length..])
            .Select(m => $"{m.Type.FullName}: Name = {m.Name ?? "(none)"}");

        await Assert.That(ModuleClasses).IsNotEmpty();
        await Assert.That(mismatched).IsEmpty().Because("each {Name}Module needs public const string Name = \"{Name}\" (C2's convention)");
    }

    [Test]
    public async Task Component_diagram_has_a_box_for_every_module_and_no_other()
    {
        var modules = ModuleClasses.Select(t => (string)t.GetField("Name")!.GetRawConstantValue()!).ToHashSet();
        var boxes = DiagramModuleBoxes();

        await Assert.That(modules.Except(boxes)).IsEmpty()
            .Because("docs/architecture/components.md has no box for these modules; add them to the 'modules' subgraph");
        await Assert.That(boxes.Except(modules)).IsEmpty()
            .Because("docs/architecture/components.md has boxes with no module behind them; remove them or add the module");
    }

    private static HashSet<string> DiagramModuleBoxes()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "architecture", "components.md"));
        var subgraph = ModulesSubgraph().Match(text);
        if (!subgraph.Success)
        {
            throw new InvalidOperationException("components.md has no 'subgraph modules … end' block.");
        }

        return [.. Box().Matches(subgraph.Groups["body"].Value).Select(m => m.Groups["id"].Value)];
    }

    [GeneratedRegex(@"subgraph modules\b[^\n]*\n(?<body>.*?)\n\s*end\b", RegexOptions.Singleline)]
    private static partial Regex ModulesSubgraph();

    [GeneratedRegex(@"^\s*(?<id>\w+)\s*[\[\(]", RegexOptions.Multiline)]
    private static partial Regex Box();

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HomeBuild.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("HomeBuild.slnx not found.");
    }
}
