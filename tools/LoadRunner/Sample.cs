namespace LoadRunner;

/// <summary>One API call. Times count from the start of the run.</summary>
/// <param name="Page">The page that caused it: <c>list</c> or <c>development</c>.</param>
/// <param name="Call">What it asked for: <c>developments</c>, <c>development</c> or <c>units</c>.</param>
/// <param name="Planned">When a visitor's page would have sent it, however busy the runner or the API was.</param>
/// <param name="Status">The HTTP status, or 0 when no answer came.</param>
/// <param name="Error">Why it counts as an error; null when it doesn't.</param>
internal sealed record Sample(int PageNumber, string Page, string Call, TimeSpan Planned, TimeSpan Sent, TimeSpan Answered, int Status, string? Error)
{
    /// <summary>What the visitor waited: from the planned time, so a late send can't hide a queue.</summary>
    public TimeSpan Latency => Answered - Planned;

    /// <summary>How late the runner itself was.</summary>
    public TimeSpan Lateness => Sent - Planned;
}