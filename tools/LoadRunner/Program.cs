using System.Globalization;

using LoadRunner;

const string usage = """
    Sends catalogue page views at a fixed rate, half lists and half developments, and reports p50, p95 and p99 per API call.
      dotnet run -c Release --project tools/LoadRunner -- --rate 4 [options]
        --url http://localhost:5090      the API
        --tenant <guid>                  the builder whose homes are browsed (a seeded one by default)
        --rate 4                         pages a second
        --seconds 60 --warmup 30         measured time, and the time before it that isn't counted
        --p95 300 --errors 1             the target: milliseconds, and percent
        --csv perf/results/run.csv       every request
        --closed                         wait for each page before the next one (to see what that hides)
    Exits 0 when the target is met, 1 when it's missed, 64 when the arguments are wrong.
    """;
var options = new Dictionary<string, string>();
string[] known = ["--url", "--tenant", "--rate", "--seconds", "--warmup", "--p95", "--errors", "--csv"];
var closed = false;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--closed")
    {
        closed = true;
    }
    else if (known.Contains(args[i]) && i + 1 < args.Length
        && (args[i] is "--url" or "--tenant" or "--csv" || double.TryParse(args[i + 1], CultureInfo.InvariantCulture, out _)))
    {
        options[args[i]] = args[++i];
    }
    else
    {
        await Console.Error.WriteLineAsync(usage);
        return 64;
    }
}

double Number(string name, double otherwise) => options.TryGetValue(name, out var text) ? double.Parse(text, CultureInfo.InvariantCulture) : otherwise;
var rate = Number("--rate", 4);
var measured = TimeSpan.FromSeconds(Number("--seconds", 60));
var warmup = TimeSpan.FromSeconds(Number("--warmup", 30));
var target = new Target(TimeSpan.FromMilliseconds(Number("--p95", 300)), Number("--errors", 1));

using var handler = new SocketsHttpHandler { PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5) };
using var http = new HttpClient(handler) { BaseAddress = new Uri(options.GetValueOrDefault("--url", "http://localhost:5090")), Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.Add(CatalogueVisitor.TenantHeader, options.GetValueOrDefault("--tenant", "0199a4f0-0000-7000-8004-000000000001"));
var developments = await CatalogueVisitor.FindDevelopmentsAsync(http, CancellationToken.None);
if (developments.Count == 0)
{
    await Console.Error.WriteLineAsync("This builder has no developments: seed the database, or pass --tenant.");
    return 64;
}

Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{(closed ? "closed" : "open")} model, {rate} pages/s over {developments.Count} developments, {warmup.TotalSeconds} s warm-up, {measured.TotalSeconds} s measured"));
var clock = new RunClock(TimeProvider.System);
var visitor = new CatalogueVisitor(http, developments, clock);
await (closed
    ? Sender.ClosedAsync(rate, warmup + measured, visitor.OpenPageAsync, clock, CancellationToken.None)
    : Sender.OpenAsync(rate, warmup + measured, visitor.OpenPageAsync, clock, CancellationToken.None));
if (options.TryGetValue("--csv", out var csv))
{
    await Report.WriteCsvAsync(csv, visitor.Samples);
}

var report = new Report(visitor.Samples, warmup, measured);
report.Print(Console.Out, target);
return report.ExitCode(target);