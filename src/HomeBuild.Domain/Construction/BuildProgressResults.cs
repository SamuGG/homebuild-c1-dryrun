namespace HomeBuild.Domain.Construction;

public sealed record MilestoneChanged(MilestoneProgress Milestone);

/// <summary>The milestone's own state doesn't allow the action (already completed, not started…).</summary>
public sealed record MilestoneStateRefused(Milestone Milestone, MilestoneStatus Status, string Reason);

/// <summary>An earlier milestone isn't finished yet.</summary>
public sealed record OutOfOrder(Milestone Milestone, Milestone Waiting);

/// <summary>The completion date is earlier than the previous milestone's.</summary>
public sealed record CompletedBeforePrevious(Milestone Milestone, DateTimeOffset PreviousCompletedAt);

/// <summary>C7 Lab 4: an admin's date correction was refused (no reason, not completed, or outside its neighbours).</summary>
public sealed record CorrectionRefused(Milestone Milestone, string Reason);

public union MilestoneResult(MilestoneChanged, MilestoneStateRefused, OutOfOrder, CompletedBeforePrevious, CorrectionRefused);

/// <summary>C7 Lab 5: recorded by <see cref="BuildProgress"/> when a milestone completes.</summary>
public sealed record MilestoneCompleted(UnitId UnitId, Milestone Milestone, DateTimeOffset CompletedAt) : IDomainEvent
{
    /// <summary>C9 Lab 2: the build progress's version after this change.</summary>
    public long Version { get; init; }

    /// <summary>C10 Lab 1: Extras are defined per development, so the event says which.</summary>
    public DevelopmentId DevelopmentId { get; init; }
}
