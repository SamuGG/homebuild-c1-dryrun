using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>
/// C5 Lab 6: a seeded, in-memory read model of build milestones per unit, so the staff board and the buyer's progress have
/// something to show. C7 replaces it with the construction state machine. Deterministic: a unit's stage comes from its ID.
/// </summary>
internal sealed class MilestoneReadModel
{
    public static readonly string[] Stages = ["Foundations", "Frame", "Roof", "First fix", "Second fix", "Handover"];

    // What a buyer may see for each stage: plain words, no site detail.
    private static readonly string[] BuyerWords = ["Groundwork has started", "The frame is going up", "The roof is on", "Wiring and plumbing are going in", "Finishing inside", "Ready to hand over"];

    // The seed is the read model's only state; C7's state machine replaces this whole class.
    private readonly uint seed = 7;

    public int StageOf(UnitId unit) => (int)(((uint)unit.Value.GetHashCode() + seed) % (uint)Stages.Length);

    /// <summary>The internal view: stage, site notes and who signed off.</summary>
    public UnitMilestones For(UnitId unit)
    {
        var stage = StageOf(unit);
        return new(stage, Stages[stage], stage == 0 ? "Awaiting soil survey sign-off" : $"Inspection passed for {Stages[stage - 1]}", stage == 0 ? null : "site-manager");
    }

    public string BuyerSummary(UnitId unit) => BuyerWords[StageOf(unit)];

    /// <summary>0–100, rounded to quarters so it can't be read as an exact schedule.</summary>
    public int BuyerPercent(UnitId unit) => (int)(Math.Round(StageOf(unit) * 4.0 / (Stages.Length - 1)) * 25);
}

internal sealed record UnitMilestones(int StageIndex, string Stage, string SiteNotes, string? SignedOffBy);
