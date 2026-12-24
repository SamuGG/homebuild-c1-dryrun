using System.Diagnostics;

using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using HomeBuild.ServiceDefaults;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>What Construction records about its own work.</summary>
internal static class ConstructionTelemetry
{
    public const string SourceName = "HomeBuild.Construction";

    private static readonly ActivitySource Source = new(SourceName);

    public static Activity? StartCompleteMilestone(UnitId unitId, Milestone milestone, Guid? tenantId) => Source.StartActivity("CompleteMilestone")
        ?.SetTag(HomeBuildTelemetry.UnitId, unitId.ToString())
        .SetTag(HomeBuildTelemetry.TenantId, tenantId?.ToString())
        .SetTag(HomeBuildTelemetry.Milestone, milestone.ToString());

    public static string OutcomeOf(MilestoneResult result) => result switch
    {
        MilestoneChanged => "completed",
        MilestoneStateRefused => "wrong_state",
        OutOfOrder => "out_of_order",
        CompletedBeforePrevious => "before_previous",
        CorrectionRefused => "correction_refused",
    };
}