using System.Runtime;

namespace HomeBuild.Api;

/// <summary>
/// One line at start-up: the GC in use and the CPUs and memory .NET sees. The container's limits decide them, not the code, so
/// the log is the only place that says what a deployed API really runs with.
/// </summary>
internal static partial class RuntimeReport
{
    public static void LogRuntime(this ILogger logger)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var settings = GC.GetConfigurationVariables();
        var gc = !GCSettings.IsServerGC ? "workstation"
            : settings.TryGetValue("GCDynamicAdaptationMode", out var mode) && Convert.ToInt64(mode, System.Globalization.CultureInfo.InvariantCulture) == 0 ? "server"
            : "server with DATAS";
        logger.RuntimeStarted(gc, GCSettings.LatencyMode is GCLatencyMode.Interactive, Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024);
    }

    [LoggerMessage(EventId = 1200, Level = LogLevel.Information, Message = "Runtime: {Gc} GC (concurrent: {Concurrent}), {Cpus} CPU(s), {MemoryMiB} MiB of memory for the heap")]
    private static partial void RuntimeStarted(this ILogger logger, string gc, bool concurrent, int cpus, long memoryMiB);
}