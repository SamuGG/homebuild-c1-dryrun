using System.Text.RegularExpressions;

namespace HomeBuild.Domain.Tests.Construction;

/// <summary>C7 Lab 2: docs/architecture/milestone-states.md shows exactly the transition table's allowed moves.</summary>
public sealed partial class MilestoneDiagramTests
{
    [Test]
    public async Task Diagram_matches_the_transition_table()
    {
        var diagram = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "docs", "architecture", "milestone-states.md"));
        var drawn = Arrow().Matches(diagram).Select(m => $"{m.Groups["from"].Value} --{m.Groups["action"].Value}--> {m.Groups["to"].Value}").ToHashSet();
        var table = MilestoneTransitionTests.Rows.Where(r => r.To is not null).Select(r => $"{r.From} --{r.Action}--> {r.To}").ToHashSet();

        await Assert.That(drawn.Except(table)).IsEmpty().Because("the diagram draws a transition the table doesn't allow");
        await Assert.That(table.Except(drawn)).IsEmpty().Because("the table allows a transition the diagram doesn't draw");
    }

    [GeneratedRegex(@"^\s*(?<from>\w+) --> (?<to>\w+): (?<action>\w+)\s*$", RegexOptions.Multiline)]
    private static partial Regex Arrow();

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
