using System.Globalization;

namespace HomeBuild.Api.Modules.Payments.Reconciliation;

/// <summary>
/// C8 Lab 6: <c>dotnet run --project src/HomeBuild.Api -- reconcile --from 2026-12-05 --to 2026-12-05 [--out file.csv]</c>.
/// Dates are UTC days, both inclusive. Writes the CSV and logs the counts per kind. Exit code 0: no mismatches; 2: some
/// (so C9's schedule can alarm on it); 1: bad arguments.
/// </summary>
internal static partial class ReconcileCommand
{
    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        var logger = services.GetRequiredService<ILogger<ReconciliationLog>>();
        if (!TryDate(args, "--from", out var from) || !TryDate(args, "--to", out var toDay) || toDay < from)
        {
            LogUsage(logger);
            return 1;
        }

        var to = toDay.AddDays(1);
        var output = Option(args, "--out") ?? $"reconciliation-{from:yyyyMMdd}-{toDay:yyyyMMdd}.csv";
        var report = await services.GetRequiredService<Reconciler>().RunAsync(from, to, CancellationToken.None);
        await File.WriteAllTextAsync(output, report.ToCsv());

        var path = Path.GetFullPath(output);
        LogSummary(logger, report.From, report.To, report.StripeSessions, report.StripeRefunds, report.Deposits, report.Refunds, report.Mismatches.Count, path);
        foreach (var kind in Enum.GetValues<MismatchKind>())
        {
            var count = report.Count(kind);
            LogKind(logger, kind, count);
        }

        return report.Mismatches.Count == 0 ? 0 : 2;
    }

    private static string? Option(string[] args, string name) =>
        Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

    private static bool TryDate(string[] args, string name, out DateTimeOffset value)
    {
        var ok = DateOnly.TryParseExact(Option(args, name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day);
        value = ok ? new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : default;
        return ok;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciliation {From:u} to {To:u}: Stripe {StripeSessions} sessions, {StripeRefunds} refunds; HomeBuild {Deposits} deposits, {Refunds} refunds; {Mismatches} mismatches; report {Path}")]
    static partial void LogSummary(ILogger logger, DateTimeOffset from, DateTimeOffset to, int stripeSessions, int stripeRefunds, int deposits, int refunds, int mismatches, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconciliation mismatches {Kind}: {Count}")]
    static partial void LogKind(ILogger logger, MismatchKind kind, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Usage: reconcile --from yyyy-MM-dd --to yyyy-MM-dd [--out file.csv]")]
    static partial void LogUsage(ILogger logger);
}

internal sealed class ReconciliationLog;
