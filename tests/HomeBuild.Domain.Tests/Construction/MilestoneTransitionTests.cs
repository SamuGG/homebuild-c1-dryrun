using HomeBuild.Domain.Construction;

using static HomeBuild.Testing.TestData;

namespace HomeBuild.Domain.Tests.Construction;

public enum MilestoneAction
{
    Start,
    Skip,
    Complete,
}

/// <summary>C7 Lab 2: the milestone transition table, one row per state and action.</summary>
public sealed class MilestoneTransitionTests
{
    /// <summary>The brief's table: the state each allowed action leads to; null means refused.</summary>
    public static readonly IReadOnlyList<(MilestoneStatus From, MilestoneAction Action, MilestoneStatus? To)> Rows =
    [
        (MilestoneStatus.NotStarted, MilestoneAction.Start, MilestoneStatus.InProgress),
        (MilestoneStatus.NotStarted, MilestoneAction.Skip, MilestoneStatus.Skipped),
        (MilestoneStatus.NotStarted, MilestoneAction.Complete, null),
        (MilestoneStatus.InProgress, MilestoneAction.Start, null),
        (MilestoneStatus.InProgress, MilestoneAction.Skip, null),
        (MilestoneStatus.InProgress, MilestoneAction.Complete, MilestoneStatus.Completed),
        (MilestoneStatus.Completed, MilestoneAction.Start, null),
        (MilestoneStatus.Completed, MilestoneAction.Skip, null),
        (MilestoneStatus.Completed, MilestoneAction.Complete, null),
        (MilestoneStatus.Skipped, MilestoneAction.Start, null),
        (MilestoneStatus.Skipped, MilestoneAction.Skip, null),
        (MilestoneStatus.Skipped, MilestoneAction.Complete, null),
    ];

    public static IEnumerable<TestDataRow<(MilestoneStatus From, MilestoneAction Action, MilestoneStatus? To)>> Table() =>
        Rows.Select(r => new TestDataRow<(MilestoneStatus, MilestoneAction, MilestoneStatus?)>(
            r, DisplayName: $"{r.From} --{r.Action}--> {(r.To is { } to ? to.ToString() : "refused")}"));

    [Test]
    public async Task Table_covers_every_state_and_action()
    {
        var pairs = Rows.Select(r => (r.From, r.Action)).Distinct().Count();

        await Assert.That(pairs).IsEqualTo(Enum.GetValues<MilestoneStatus>().Length * Enum.GetValues<MilestoneAction>().Length);
        await Assert.That(Rows.Count).IsEqualTo(pairs);
    }

    [Test]
    [MethodDataSource(nameof(Table))]
    public async Task Milestone_allows_only_the_tables_transitions(MilestoneStatus from, MilestoneAction action, MilestoneStatus? to)
    {
        // The first milestone, so no rule between milestones gets in the way.
        var progress = ABuildProgress().Build();
        var milestone = Milestone.Foundations;
        _ = from switch
        {
            MilestoneStatus.NotStarted => default,
            MilestoneStatus.InProgress => progress.Start(milestone),
            MilestoneStatus.Completed => (progress.Start(milestone), progress.Complete(milestone, "site-manager", Now)).Item2,
            MilestoneStatus.Skipped => progress.Skip(milestone),
            _ => throw new ArgumentOutOfRangeException(nameof(from)),
        };
        await Assert.That(progress[milestone].Status).IsEqualTo(from);

        var result = action switch
        {
            MilestoneAction.Start => progress.Start(milestone),
            MilestoneAction.Skip => progress.Skip(milestone),
            MilestoneAction.Complete => progress.Complete(milestone, "site-manager", Now),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        if (to is { } expected)
        {
            await Assert.That(result.Value).IsTypeOf<MilestoneChanged>();
            await Assert.That(progress[milestone].Status).IsEqualTo(expected);
        }
        else
        {
            await Assert.That(result.Value).IsTypeOf<MilestoneStateRefused>();
            await Assert.That(progress[milestone].Status).IsEqualTo(from);
        }
    }
}