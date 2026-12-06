using HomeBuild.Domain.Construction;

namespace HomeBuild.Api.Modules.Extras;

/// <summary>
/// C10 Lab 1: whether an extra is open, from the latest milestone a unit has completed (milestones complete in order). Open
/// once the unlock milestone is complete; closed again once the close milestone is.
/// </summary>
internal static class ExtrasRules
{
    public static bool IsOpen(ExtraDefinition extra, Milestone? latest) =>
        latest is { } m && m >= extra.UnlockMilestone && m < extra.CloseMilestone;
}
