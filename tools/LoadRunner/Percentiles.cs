namespace LoadRunner;

internal static class Percentiles
{
    /// <summary>The nearest-rank percentile: the smallest value that at least <paramref name="percent"/>% of the values don't exceed.</summary>
    public static double Of(IEnumerable<double> values, double percent)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(percent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);
        var sorted = values.Order().ToArray();
        return sorted.Length == 0 ? double.NaN : sorted[(int)Math.Ceiling(percent / 100 * sorted.Length) - 1];
    }
}