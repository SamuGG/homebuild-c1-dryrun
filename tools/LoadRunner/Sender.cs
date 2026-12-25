namespace LoadRunner;

/// <summary>Opens page number n, planned for a time since the start of the run, and finishes when the page has all its answers.</summary>
internal delegate Task OpenPage(int number, TimeSpan planned);

internal static class Sender
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(5);

    /// <summary>
    /// Open model: page n leaves at n / rate, whether or not earlier ones were answered. The timer only wakes the loop;
    /// each tick sends every page that is due by the clock, so the rate doesn't depend on how often the timer manages to fire.
    /// </summary>
    public static async Task OpenAsync(double pagesPerSecond, TimeSpan duration, OpenPage open, RunClock clock, CancellationToken cancellationToken)
    {
        var pages = PageCount(pagesPerSecond, duration);
        var pending = new List<Task>(pages);
        using var timer = new PeriodicTimer(Tick, clock.Time);
        while (true)
        {
            while (pending.Count < pages && PlannedAt(pending.Count, pagesPerSecond) is var planned && planned <= clock.Elapsed)
            {
                pending.Add(open(pending.Count, planned));
            }

            if (pending.Count == pages)
            {
                break;
            }

            await timer.WaitForNextTickAsync(cancellationToken);
        }

        await Task.WhenAll(pending);
    }

    /// <summary>
    /// Closed model, for comparison only: the next page waits for the last answer, and its time counts from when it was
    /// really sent. A slow system slows this sender down, so the wait that visitors would feel is never recorded.
    /// </summary>
    public static async Task ClosedAsync(double pagesPerSecond, TimeSpan duration, OpenPage open, RunClock clock, CancellationToken cancellationToken)
    {
        for (var number = 0; number < PageCount(pagesPerSecond, duration); number++)
        {
            var wait = PlannedAt(number, pagesPerSecond) - clock.Elapsed;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, clock.Time, cancellationToken);
            }

            await open(number, clock.Elapsed);
        }
    }

    private static int PageCount(double pagesPerSecond, TimeSpan duration) => (int)Math.Round(pagesPerSecond * duration.TotalSeconds);

    private static TimeSpan PlannedAt(int number, double pagesPerSecond) => TimeSpan.FromSeconds(number / pagesPerSecond);
}