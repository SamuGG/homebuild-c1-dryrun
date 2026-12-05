namespace HomeBuild.Domain.Construction;

/// <summary>
/// C7 Lab 2: one milestone's state (State pattern). Each state decides only what its own milestone may do; rules
/// between milestones stay in <see cref="BuildProgress"/>. Closed, so switches over the states stay exhaustive.
/// </summary>
public closed record class MilestoneState
{
    public static MilestoneState Of(MilestoneStatus status) => status switch
    {
        MilestoneStatus.NotStarted => new NotStarted(),
        MilestoneStatus.InProgress => new InProgress(),
        MilestoneStatus.Completed => new Completed(),
        MilestoneStatus.Skipped => new Skipped(),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public MilestoneStatus Status => this switch
    {
        NotStarted => MilestoneStatus.NotStarted,
        InProgress => MilestoneStatus.InProgress,
        Completed => MilestoneStatus.Completed,
        Skipped => MilestoneStatus.Skipped,
    };

    public virtual StateResult Start() => new StateRefused("The milestone can't start now.");

    public virtual StateResult Skip() => new StateRefused("The milestone can't be skipped now.");

    public virtual StateResult Complete() => new StateRefused("The milestone can't be completed now.");
}

public sealed record NotStarted : MilestoneState
{
    public override StateResult Start() => new StateMoved(new InProgress());

    public override StateResult Skip() => new StateMoved(new Skipped());

    public override StateResult Complete() => new StateRefused("Start the milestone before completing it.");
}

public sealed record InProgress : MilestoneState
{
    public override StateResult Complete() => new StateMoved(new Completed());

    public override StateResult Start() => new StateRefused("The milestone has already started.");

    public override StateResult Skip() => new StateRefused("The milestone has already started.");
}

/// <summary>Final: every action is refused.</summary>
public sealed record Completed : MilestoneState
{
    public override StateResult Start() => Finished;

    public override StateResult Skip() => Finished;

    public override StateResult Complete() => Finished;

    private static StateRefused Finished => new("The milestone is finished.");
}

/// <summary>Final: every action is refused.</summary>
public sealed record Skipped : MilestoneState
{
    public override StateResult Start() => Finished;

    public override StateResult Skip() => Finished;

    public override StateResult Complete() => Finished;

    private static StateRefused Finished => new("The milestone is finished.");
}

public sealed record StateMoved(MilestoneState To);

public sealed record StateRefused(string Reason);

public union StateResult(StateMoved, StateRefused);
