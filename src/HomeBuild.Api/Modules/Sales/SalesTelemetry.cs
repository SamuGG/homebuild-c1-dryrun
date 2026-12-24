using System.Diagnostics;
using System.Diagnostics.Metrics;

using HomeBuild.Domain;
using HomeBuild.ServiceDefaults;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>What Sales records about its own work. The meter comes from the host's factory, so two hosts never share one.</summary>
internal sealed class SalesTelemetry(IMeterFactory meters)
{
    public const string SourceName = "HomeBuild.Sales";

    private static readonly ActivitySource Source = new(SourceName);

    private readonly Counter<long> reservations = meters.Create(SourceName).CreateCounter<long>(
        "homebuild.reservations", unit: "{reservation}", description: "Attempts to reserve a unit, by outcome.");

    public static Activity? StartReserve(UnitId unitId, Guid? tenantId) => Source.StartActivity("Reserve")
        ?.SetTag(HomeBuildTelemetry.UnitId, unitId.ToString())
        .SetTag(HomeBuildTelemetry.TenantId, tenantId?.ToString());

    /// <summary>All three are answers the business expects. A sold unit is one of them, not an error.</summary>
    public void Reserved(Activity? span, ReserveResult result)
    {
        var outcome = result switch
        {
            Domain.Reserved => "reserved",
            UnitUnavailable => "unit_unavailable",
            DepositRejected => "rejected",
        };
        span?.SetTag(HomeBuildTelemetry.Outcome, outcome);
        reservations.Add(1, new KeyValuePair<string, object?>(HomeBuildTelemetry.Outcome, outcome));
    }
}