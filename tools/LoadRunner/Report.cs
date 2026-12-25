using System.Globalization;

namespace LoadRunner;

/// <summary>What a run must achieve: p95 of every API call, and the share of calls that may fail.</summary>
internal sealed record Target(TimeSpan P95, double ErrorPercent);

/// <summary>A run's numbers, for the calls planned after the warm-up.</summary>
internal sealed class Report
{
    private readonly IReadOnlyList<Sample> _samples;
    private readonly TimeSpan _warmup;
    private readonly TimeSpan _measured;

    public Report(IEnumerable<Sample> samples, TimeSpan warmup, TimeSpan measured)
    {
        // A page belongs to the warm-up or to the run as a whole, by when its first call was planned.
        _samples = [.. samples.GroupBy(s => s.PageNumber).Where(p => p.Min(s => s.Planned) >= warmup).SelectMany(p => p)];
        _warmup = warmup;
        _measured = measured;
    }

    public double P50 => Latency(50);

    public double P95 => Latency(95);

    public double P99 => Latency(99);

    private double Latency(double percent) => Percentiles.Of(_samples.Select(s => s.Latency.TotalMilliseconds), percent);

    public int Errors => _samples.Count(s => s.Error is not null);

    public double ErrorPercent => _samples.Count == 0 ? 100 : 100.0 * Errors / _samples.Count;

    /// <summary>Calls answered in the measured time: falls behind the rate sent when the API can't keep up.</summary>
    public double AnsweredPerSecond => _samples.Count(s => s.Answered <= _warmup + _measured) / _measured.TotalSeconds;

    public double SentPerSecond => _samples.Count(s => s.Sent <= _warmup + _measured) / _measured.TotalSeconds;

    /// <summary>Pages that had their last answer in the measured time: the rate achieved, not the one asked for.</summary>
    public double PagesPerSecond => _samples.GroupBy(s => s.PageNumber).Count(p => p.Max(s => s.Answered) <= _warmup + _measured) / _measured.TotalSeconds;

    /// <summary>From a page's planned time to its last answer.</summary>
    public double PageP95 => Percentiles.Of(_samples.GroupBy(s => s.PageNumber)
        .Select(p => (p.Max(s => s.Answered) - p.Min(s => s.Planned)).TotalMilliseconds), 95);

    /// <summary>Only pages' first calls leave on the timer. The others follow an answer at once, and would hide a late runner.</summary>
    public double LatenessP95 => Percentiles.Of(_samples.GroupBy(s => s.PageNumber).Select(p => p.MinBy(s => s.Planned)!.Lateness.TotalMilliseconds), 95);

    public double LatenessMax => _samples.Count == 0 ? double.NaN : _samples.Max(s => s.Lateness.TotalMilliseconds);

    public bool Meets(Target target) => P95 <= target.P95.TotalMilliseconds && ErrorPercent <= target.ErrorPercent;

    /// <summary>0 when the target is met, 1 when it's missed.</summary>
    public int ExitCode(Target target) => Meets(target) ? 0 : 1;

    public void Print(TextWriter output, Target target)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"pages/s {PagesPerSecond:F1} | calls/s sent {SentPerSecond:F1}, answered {AnsweredPerSecond:F1} | p50 {P50:F0} ms, p95 {P95:F0} ms, p99 {P99:F0} ms | whole page p95 {PageP95:F0} ms | errors {Errors} of {_samples.Count} ({ErrorPercent:F2}%)"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"runner late by p95 {LatenessP95:F1} ms, max {LatenessMax:F1} ms{(LatenessP95 > 20 ? ": TOO LATE, these numbers are about the runner" : "")}"));
        foreach (var kind in _samples.Where(s => s.Error is not null).GroupBy(s => (s.Error, s.Status)))
        {
            output.WriteLine($"  error {kind.Key.Error} (status {kind.Key.Status}): {kind.Count()}");
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"target p95 {target.P95.TotalMilliseconds:F0} ms, errors {target.ErrorPercent:F1}%: {(Meets(target) ? "met" : "MISSED")}"));
    }

    /// <summary>Every request, the warm-up included, so a chart can show how the run began.</summary>
    public static async Task WriteCsvAsync(string path, IEnumerable<Sample> samples)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await using var file = new StreamWriter(path);
        await file.WriteLineAsync("page_number,page,call,planned_ms,sent_ms,answered_ms,latency_ms,status,error");
        foreach (var s in samples.OrderBy(s => s.Planned))
        {
            await file.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"{s.PageNumber},{s.Page},{s.Call},{s.Planned.TotalMilliseconds:F1},{s.Sent.TotalMilliseconds:F1},{s.Answered.TotalMilliseconds:F1},{s.Latency.TotalMilliseconds:F1},{s.Status},{s.Error}"));
        }
    }
}