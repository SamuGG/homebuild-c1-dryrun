namespace HomeBuild.Domain.Construction;

/// <summary>
/// C7 Lab 1: one unit's build progress, the consistency boundary for its milestones. The rules that must hold in one
/// transaction live here: milestones complete in order, a completion can't predate the previous one, and practical
/// completion needs everything before it finished. The unit, its development and the site manager are references by ID.
/// </summary>
public sealed class BuildProgress
{
    private readonly List<MilestoneProgress> milestones;

    public BuildProgress(UnitId unitId, DevelopmentId developmentId, IEnumerable<MilestoneProgress> milestones)
    {
        UnitId = unitId;
        DevelopmentId = developmentId;
        this.milestones = [.. milestones.OrderBy(m => m.Milestone)];
        if (this.milestones.Select(m => m.Milestone).SequenceEqual(Enum.GetValues<Milestone>()) is false)
        {
            throw new ArgumentException("Build progress needs exactly one entry per milestone.", nameof(milestones));
        }
    }

    // For EF Core: it sets the fields itself when it loads a row.
    private BuildProgress() => milestones = [];

    /// <summary>A new build: every milestone not started, planned on the given dates.</summary>
    public static BuildProgress Plan(UnitId unitId, DevelopmentId developmentId, IReadOnlyDictionary<Milestone, DateOnly> plannedOn) =>
        new(unitId, developmentId, Enum.GetValues<Milestone>().Select(m => new MilestoneProgress(m, MilestoneStatus.NotStarted, plannedOn[m])));

    public UnitId UnitId { get; private set; }

    public DevelopmentId DevelopmentId { get; private set; }

    public IReadOnlyList<MilestoneProgress> Milestones => milestones;

    public MilestoneProgress this[Milestone milestone] => milestones[(int)milestone];

    private static bool Finished(MilestoneProgress m) => m.Status is MilestoneStatus.Completed or MilestoneStatus.Skipped;

    public MilestoneResult Start(Milestone milestone)
    {
        var current = this[milestone];
        switch (current.Status)
        {
            case MilestoneStatus.NotStarted:
                return Replace(current with { Status = MilestoneStatus.InProgress });
            case MilestoneStatus.InProgress:
                return new MilestoneStateRefused(milestone, current.Status, "The milestone has already started.");
            case MilestoneStatus.Completed:
            case MilestoneStatus.Skipped:
                return new MilestoneStateRefused(milestone, current.Status, "The milestone is finished.");
            default:
                throw new ArgumentOutOfRangeException(nameof(milestone), current.Status, null);
        }
    }

    public MilestoneResult Complete(Milestone milestone, string completedBy, DateTimeOffset at)
    {
        var current = this[milestone];
        switch (current.Status)
        {
            case MilestoneStatus.InProgress:
                break;
            case MilestoneStatus.NotStarted:
                return new MilestoneStateRefused(milestone, current.Status, "Start the milestone before completing it.");
            case MilestoneStatus.Completed:
            case MilestoneStatus.Skipped:
                return new MilestoneStateRefused(milestone, current.Status, "The milestone is finished.");
            default:
                throw new ArgumentOutOfRangeException(nameof(milestone), current.Status, null);
        }

        // Rules between milestones: every earlier one finished (so practical completion needs all of them), and no
        // completion earlier than the last earlier one's.
        if (milestones.Take((int)milestone).FirstOrDefault(m => !Finished(m)) is { } waiting)
        {
            return new OutOfOrder(milestone, waiting.Milestone);
        }

        if (milestones.Take((int)milestone).LastOrDefault(m => m.CompletedAt is not null) is { CompletedAt: { } previous } && at < previous)
        {
            return new CompletedBeforePrevious(milestone, previous);
        }

        return Replace(current with { Status = MilestoneStatus.Completed, CompletedAt = at, CompletedBy = completedBy });
    }

    private MilestoneChanged Replace(MilestoneProgress changed)
    {
        milestones[(int)changed.Milestone] = changed;
        return new MilestoneChanged(changed);
    }
}
