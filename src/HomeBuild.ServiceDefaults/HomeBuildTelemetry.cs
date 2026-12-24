using System.Diagnostics;

namespace HomeBuild.ServiceDefaults;

/// <summary>
/// Attribute names shared by every module's spans and metrics. OpenTelemetry's semantic conventions come first; these are
/// the ones they don't cover. No attribute holds a name, an email address or free text, and IDs go on spans, never on metrics
/// (each distinct value would be another time series).
/// </summary>
public static class HomeBuildTelemetry
{
    public const string UnitId = "homebuild.unit_id";
    public const string TenantId = "homebuild.tenant_id";
    public const string ReservationId = "homebuild.reservation_id";
    public const string Milestone = "homebuild.milestone";
    public const string Outcome = "homebuild.outcome";

    /// <summary>
    /// The operation broke. The exception's type only: its message can hold personal data. An expected refusal is an
    /// <see cref="Outcome"/> instead, and leaves the status unset.
    /// </summary>
    public static void Fail(this Activity? span, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        span?.SetTag("error.type", exception.GetType().FullName).SetStatus(ActivityStatusCode.Error);
    }
}