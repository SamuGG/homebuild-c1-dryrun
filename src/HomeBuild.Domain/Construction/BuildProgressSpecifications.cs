namespace HomeBuild.Domain.Construction;

/// <summary>C7 Lab 3: board filters as specifications, usable in memory and in EF Core queries.</summary>
public static class BuildProgressSpecifications
{
    /// <summary>A milestone's planned date has passed and it isn't finished (a skipped milestone isn't behind).</summary>
    public static Specification<BuildProgress> BehindSchedule(DateOnly today) => new(b =>
        b.Milestones.Any(m => m.PlannedOn < today && m.Status != MilestoneStatus.Completed && m.Status != MilestoneStatus.Skipped));

    /// <summary>
    /// Practical completion done. The brief also requires no open defects ("C5's <c>OpenDefects</c>"), which don't exist
    /// in this codebase; C10's snags add that clause.
    /// </summary>
    public static Specification<BuildProgress> ReadyForHandover() => new(b =>
        b.Milestones.Any(m => m.Milestone == Milestone.PracticalCompletion && m.Status == MilestoneStatus.Completed));
}
