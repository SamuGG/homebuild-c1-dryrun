namespace HomeBuild.Domain.Construction;

public sealed record MilestoneChanged(MilestoneProgress Milestone);

/// <summary>The milestone's own state doesn't allow the action (already completed, not started…).</summary>
public sealed record MilestoneStateRefused(Milestone Milestone, MilestoneStatus Status, string Reason);

/// <summary>An earlier milestone isn't finished yet.</summary>
public sealed record OutOfOrder(Milestone Milestone, Milestone Waiting);

/// <summary>The completion date is earlier than the previous milestone's.</summary>
public sealed record CompletedBeforePrevious(Milestone Milestone, DateTimeOffset PreviousCompletedAt);

public union MilestoneResult(MilestoneChanged, MilestoneStateRefused, OutOfOrder, CompletedBeforePrevious);
