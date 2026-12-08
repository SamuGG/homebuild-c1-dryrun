using System.Diagnostics;

using Microsoft.AspNetCore.Mvc;

namespace HomeBuild.Api;

/// <summary>One <c>type</c> URI per business failure (RFC 9457), and the helper that builds those ProblemDetails.</summary>
internal static class ProblemTypes
{
    public const string UnitUnavailable = "https://homebuild.dev/problems/unit-unavailable";
    public const string DepositRejected = "https://homebuild.dev/problems/deposit-rejected";
    public const string ReservationNotCancellable = "https://homebuild.dev/problems/reservation-not-cancellable";

    /// <summary>ProblemDetails built by hand skip CustomizeProblemDetails, so this adds the same traceId.</summary>
    public static ProblemDetails Create(HttpContext context, int status, string type, string title, string? detail = null) => new()
    {
        Status = status,
        Type = type,
        Title = title,
        Detail = detail,
        Extensions = { ["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier },
    };
}