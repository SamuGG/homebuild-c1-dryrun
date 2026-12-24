using System.Diagnostics;

using HomeBuild.Messaging.Contracts;
using HomeBuild.ServiceDefaults;

namespace HomeBuild.Workers.Contracts;

/// <summary>What Contracts records about its own work.</summary>
internal static class ContractsTelemetry
{
    public const string SourceName = "HomeBuild.Contracts";

    private static readonly ActivitySource Source = new(SourceName);

    public static Activity? StartIssueContract(DepositPaidMessage paid) => Source.StartActivity("IssueContract")
        ?.SetTag(HomeBuildTelemetry.ReservationId, paid.ReservationId.ToString())
        .SetTag(HomeBuildTelemetry.UnitId, paid.UnitId?.ToString())
        .SetTag(HomeBuildTelemetry.TenantId, paid.TenantId.ToString());
}