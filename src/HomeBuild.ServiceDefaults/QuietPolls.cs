using System.Diagnostics;

using OpenTelemetry.Trace;

namespace HomeBuild.ServiceDefaults;

/// <summary>
/// Keeps polls out of the traces. The relays, the queue consumers and the readiness checks look for work all day, and each
/// look would be a trace of nothing. A poller starts its look inside a root span named <c>poll …</c>; this sampler drops
/// that root, and everything inside follows its parent. Work that a poll finds starts from its own message's context, so it
/// is still recorded.
/// </summary>
/// <remarks>
/// Not "drop every root that is a client call": the staff board runs over a SignalR circuit, where a click's API call has
/// no parent either, and dropping it would lose the whole request.
/// </remarks>
public sealed class QuietPolls(Sampler inner) : Sampler
{
    /// <summary>HomeBuild.Messaging's pollers use the same prefix; it can't reference this project.</summary>
    public const string Prefix = "poll ";

    private static readonly ActivitySource Source = new("HomeBuild.ServiceDefaults");

    /// <summary>What a service samples: polls never, <paramref name="ratio"/> of the other new traces, and a parent's decision always.</summary>
    public static Sampler WithRatio(double ratio) => new ParentBasedSampler(new QuietPolls(new TraceIdRatioBasedSampler(ratio)));

    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters)
    {
        ArgumentNullException.ThrowIfNull(samplingParameters.Name);
        return samplingParameters.Name.StartsWith(Prefix, StringComparison.Ordinal)
            ? new SamplingResult(SamplingDecision.Drop)
            : inner.ShouldSample(samplingParameters);
    }

    internal static Activity? StartPoll(string what) => Source.StartActivity(Prefix + what);
}