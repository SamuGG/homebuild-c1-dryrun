using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace HomeBuild.Testing;

/// <summary>
/// The spans HomeBuild's own sources emit, as an exporter would see them. A listener hears the whole process and tests run
/// in parallel, so a test reads only the trace it started (<see cref="TraceParent"/>).
/// </summary>
public sealed class SpanCapture : IDisposable
{
    private readonly ConcurrentQueue<Activity> stopped = new();
    private readonly ActivityListener listener;

    public SpanCapture()
    {
        listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name.StartsWith("HomeBuild.", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = stopped.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);
    }

    public ActivityTraceId TraceId { get; } = ActivityTraceId.CreateRandom();

    /// <summary>The W3C header that puts a request in this test's trace.</summary>
    public string TraceParent => $"00-{TraceId}-{ActivitySpanId.CreateRandom()}-01";

    public IReadOnlyList<Activity> Spans => [.. stopped.Where(s => s.TraceId == TraceId)];

    public IReadOnlyList<Activity> Named(string name) => [.. Spans.Where(s => s.OperationName == name)];

    public void Dispose() => listener.Dispose();
}

public static partial class TelemetryRules
{
    /// <summary>
    /// The attributes that break the rule "no name, email address or free text". HomeBuild's attributes hold an ID, a
    /// number or one word from a fixed list, so anything else (a space, an @) is reported, as is any of <paramref name="people"/>.
    /// </summary>
    public static IReadOnlyList<string> PersonalData(IEnumerable<KeyValuePair<string, object?>> attributes, params IEnumerable<string> people)
    {
        var known = people.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. attributes
            .Where(a => a.Value is string text && (known.Contains(text) || !IdOrWord().IsMatch(text)))
            .Select(a => a.Key)];
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]*$")]
    private static partial Regex IdOrWord();
}