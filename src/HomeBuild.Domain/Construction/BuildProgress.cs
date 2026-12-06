namespace HomeBuild.Domain.Construction;

/// <summary>
/// C7 Lab 1: one unit's build progress, the consistency boundary for its milestones. The rules that must hold in one
/// transaction live here: milestones complete in order, a completion can't predate the previous one, and practical
/// completion needs everything before it finished. The unit, its development and the site manager are references by ID.
/// </summary>
public sealed class BuildProgress : IHasDomainEvents
{
    private readonly List<MilestoneProgress> milestones;
    private readonly List<IDomainEvent> events = [];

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

    /// <summary>
    /// C9 Lab 2: incremented by every change, so an event can carry the version it produced and a consumer can ignore an
    /// older one (Card 27). xmin still guards concurrent saves, but it is assigned at commit, too late for the event.
    /// </summary>
    public long Version { get; private set; }

    // An IList so EF Core can map it as a complex collection (C7 Lab 3); read-only, so callers still can't change it.
    public IList<MilestoneProgress> Milestones => milestones.AsReadOnly();

    public MilestoneProgress this[Milestone milestone] => milestones[(int)milestone];

    /// <summary>C7 Lab 5: what happened since the aggregate was loaded; the dispatcher clears it after collecting.</summary>
    public IReadOnlyList<IDomainEvent> DomainEvents => events;

    public void ClearDomainEvents() => events.Clear();

    private static bool Finished(MilestoneProgress m) => m.Status is MilestoneStatus.Completed or MilestoneStatus.Skipped;

    public MilestoneResult Start(Milestone milestone) => Apply(milestone, MilestoneState.Of(this[milestone].Status).Start());

    public MilestoneResult Skip(Milestone milestone) => Apply(milestone, MilestoneState.Of(this[milestone].Status).Skip());

    public MilestoneResult Complete(Milestone milestone, string completedBy, DateTimeOffset at)
    {
        var current = this[milestone];
        if (MilestoneState.Of(current.Status).Complete() is StateRefused refused)
        {
            return new MilestoneStateRefused(milestone, current.Status, refused.Reason);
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

        var changed = Replace(current with { Status = MilestoneStatus.Completed, CompletedAt = at, CompletedBy = completedBy });
        events.Add(new MilestoneCompleted(UnitId, milestone, at) { Version = Version, DevelopmentId = DevelopmentId });
        return changed;
    }

    /// <summary>
    /// C7 Lab 4: an admin corrects a completed milestone's date. It must stay between its completed neighbours, and a reason
    /// is required. Who completed it doesn't change.
    /// </summary>
    public MilestoneResult CorrectCompletion(Milestone milestone, DateTimeOffset completedAt, string reason)
    {
        var current = this[milestone];
        if (string.IsNullOrWhiteSpace(reason))
        {
            return new CorrectionRefused(milestone, "A correction needs a reason.");
        }

        if (current.Status != MilestoneStatus.Completed)
        {
            return new CorrectionRefused(milestone, $"Only a completed milestone can be corrected; it is {current.Status}.");
        }

        var previous = milestones.Take((int)milestone).LastOrDefault(m => m.CompletedAt is not null)?.CompletedAt;
        var next = milestones.Skip((int)milestone + 1).FirstOrDefault(m => m.CompletedAt is not null)?.CompletedAt;
        if (completedAt < previous || completedAt > next)
        {
            return new CorrectionRefused(milestone, $"The date must stay between {previous:O} and {next:O}.");
        }

        return Replace(current with { CompletedAt = completedAt });
    }

    private MilestoneResult Apply(Milestone milestone, StateResult result) => result switch
    {
        StateMoved moved => Replace(this[milestone] with { Status = moved.To.Status }),
        StateRefused refused => new MilestoneStateRefused(milestone, this[milestone].Status, refused.Reason),
    };

    private MilestoneChanged Replace(MilestoneProgress changed)
    {
        milestones[(int)changed.Milestone] = changed;
        Version++;
        return new MilestoneChanged(changed);
    }
}
