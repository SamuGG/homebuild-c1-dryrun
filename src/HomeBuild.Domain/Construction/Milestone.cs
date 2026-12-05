namespace HomeBuild.Domain.Construction;

/// <summary>C7 Lab 1: a unit's build milestones, in the order they must complete.</summary>
public enum Milestone
{
    Foundations,
    Frame,
    Roof,
    FirstFix,
    Plastering,
    SecondFix,
    UtilitiesConnected,
    PracticalCompletion,
}

public enum MilestoneStatus
{
    NotStarted,
    InProgress,
    Completed,
    Skipped,
}

/// <summary>One milestone inside the aggregate. Who completed it is a reference by name, not an object.</summary>
public sealed record MilestoneProgress(
    Milestone Milestone,
    MilestoneStatus Status,
    DateOnly PlannedOn,
    DateTimeOffset? CompletedAt = null,
    string? CompletedBy = null);
