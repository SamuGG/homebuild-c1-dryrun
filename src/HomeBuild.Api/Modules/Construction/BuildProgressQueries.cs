using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>C7 Lab 1: what other modules may ask Construction about a unit's build (Sales' buyer view asks).</summary>
public interface IBuildProgressQueries
{
    Task<IReadOnlyDictionary<UnitId, BuildStage>> StagesAsync(IReadOnlyCollection<UnitId> unitIds, CancellationToken cancellationToken);
}

/// <summary>Where a build is: the current milestone (the first one not finished), its index, and how many there are.</summary>
public sealed record BuildStage(int Index, int Count, string Name, MilestoneProgress? LastCompleted)
{
    public static readonly string[] Names = ["Foundations", "Frame", "Roof", "First fix", "Plastering", "Second fix", "Utilities connected", "Practical completion"];

    public static BuildStage Of(BuildProgress progress)
    {
        var current = progress.Milestones.FirstOrDefault(m => m.Status is not (MilestoneStatus.Completed or MilestoneStatus.Skipped));
        var index = current is null ? Names.Length - 1 : (int)current.Milestone;
        return new(index, Names.Length, Names[index], progress.Milestones.LastOrDefault(m => m.Status == MilestoneStatus.Completed));
    }
}

internal sealed class BuildProgressQueries(ConstructionDbContext db) : IBuildProgressQueries
{
    public async Task<IReadOnlyDictionary<UnitId, BuildStage>> StagesAsync(IReadOnlyCollection<UnitId> unitIds, CancellationToken cancellationToken) =>
        (await db.BuildProgress.AsNoTracking().Where(b => unitIds.Contains(b.UnitId)).ToListAsync(cancellationToken))
            .ToDictionary(b => b.UnitId, BuildStage.Of);
}