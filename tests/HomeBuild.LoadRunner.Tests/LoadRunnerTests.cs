using LoadRunner;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace HomeBuild.LoadRunner.Tests;

public sealed class LoadRunnerTests
{
    private static readonly Guid Development = Guid.Parse("0199a4f0-0000-7000-8000-000000000001");

    [Test]
    [Timeout(10_000)]
    public async Task Slow_answers_do_not_slow_the_sender(CancellationToken cancellationToken)
    {
        // The server answers nobody until every page's first call has arrived: a sender that waits for an answer never gets there.
        const int pages = 20;
        var arrived = 0;
        var everyoneIsHere = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await StartServerAsync(async context =>
        {
            if (Interlocked.Increment(ref arrived) == pages)
            {
                everyoneIsHere.SetResult();
            }

            await everyoneIsHere.Task.WaitAsync(cancellationToken);
            await AnswerAsync(context);
        });
        using var http = Client(server);
        var clock = new RunClock(TimeProvider.System);
        var visitor = new CatalogueVisitor(http, [Development], clock);

        await Sender.OpenAsync(40, TimeSpan.FromSeconds(0.5), visitor.OpenPageAsync, clock, cancellationToken);

        await Assert.That(visitor.Samples.Where(s => s.Error is not null)).IsEmpty();
        await Assert.That(visitor.Samples.Select(s => s.PageNumber).Distinct().Count()).IsEqualTo(pages);
    }

    [Test]
    [Timeout(10_000)]
    public async Task Latency_counts_from_the_planned_send_time(CancellationToken cancellationToken)
    {
        // The runner's clock jumps a second, as if it had been too busy to send: ten pages are due and all leave late. The
        // answers are instant, so the whole latency is the wait since the planned time.
        var time = new FakeTimeProvider();
        var clock = new RunClock(time);
        using var http = new HttpClient(new InstantAnswers()) { BaseAddress = new Uri("http://api.test") };
        var visitor = new CatalogueVisitor(http, [Development], clock);

        var run = Sender.OpenAsync(10, TimeSpan.FromSeconds(1), visitor.OpenPageAsync, clock, cancellationToken);
        time.Advance(TimeSpan.FromSeconds(1));
        await run;

        var first = visitor.Samples.Where(s => s.Call is not ("units" or "counts")).OrderBy(s => s.PageNumber).ToList();
        using (Assert.Multiple())
        {
            await Assert.That(first).Count().IsEqualTo(10);
            await Assert.That(first[0].Latency).IsEqualTo(TimeSpan.Zero); // page 0 is due at once
            await Assert.That(first[1].Latency).IsEqualTo(TimeSpan.FromMilliseconds(900));
            await Assert.That(first[9].Latency).IsEqualTo(TimeSpan.FromMilliseconds(100));
        }
    }

    [Test]
    [Arguments(50, 5)]
    [Arguments(90, 9)]
    [Arguments(95, 10)]
    [Arguments(99, 10)]
    [Arguments(100, 10)]
    [Arguments(1, 1)]
    public async Task Percentiles_match_a_known_list(double percent, double expected) =>
        await Assert.That(Percentiles.Of([7, 1, 10, 3, 9, 2, 8, 4, 6, 5], percent)).IsEqualTo(expected);

    [Test]
    public async Task Empty_answers_count_as_errors()
    {
        // What the API says without the right X-Tenant-Id: row-level security hides every row, and the status is still 200.
        await using var server = await StartServerAsync(context =>
        {
            context.Response.ContentType = "application/json";
            return context.Response.WriteAsync(IsUnits(context) ? "[]" : """{"items":[],"page":1,"size":100,"total":0}""");
        });
        using var http = Client(server);
        var visitor = new CatalogueVisitor(http, [Development], new RunClock(TimeProvider.System));

        await visitor.OpenPageAsync(0, TimeSpan.Zero);

        await Assert.That(visitor.Samples).Count().IsEqualTo(2);
        await Assert.That(visitor.Samples).All(s => s.Status == 200 && s.Error == "empty");
    }

    [Test]
    [Arguments(200, 0, 0)]
    [Arguments(301, 0, 1)] // p95 over the target
    [Arguments(200, 2, 1)] // too many errors
    public async Task Exit_code_reports_a_missed_target(int latency, int errors, int expected)
    {
        var samples = Enumerable.Range(0, 100).Select(i => new Sample(i, "list", "units", TimeSpan.FromSeconds(i), TimeSpan.FromSeconds(i),
            TimeSpan.FromSeconds(i) + TimeSpan.FromMilliseconds(latency), 200, i < errors ? "empty" : null));
        var report = new Report(samples, TimeSpan.Zero, TimeSpan.FromSeconds(100));

        await Assert.That(report.ExitCode(new Target(TimeSpan.FromMilliseconds(300), ErrorPercent: 1))).IsEqualTo(expected);
    }

    [Test]
    public async Task Late_pages_and_slow_answers_are_not_averaged_away()
    {
        // Each page's first call leaves 100 ms late and twelve more follow on time. The answers take 10 s, so of 100 pages, one a
        // second, only the first 90 are complete when the measured time ends.
        var samples = Enumerable.Range(0, 100).SelectMany(page => Enumerable.Range(0, 13).Select(call =>
        {
            var planned = TimeSpan.FromSeconds(page) + TimeSpan.FromMilliseconds(call);
            return new Sample(page, "list", "units", planned, planned + TimeSpan.FromMilliseconds(call == 0 ? 100 : 0), planned + TimeSpan.FromSeconds(10), 200, null);
        }));
        var report = new Report(samples, TimeSpan.Zero, TimeSpan.FromSeconds(100));

        await Assert.That(report.LatenessP95).IsEqualTo(100);
        await Assert.That(report.PagesPerSecond).IsEqualTo(0.90);
    }

    private static async Task<WebApplication> StartServerAsync(RequestDelegate answer)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.Run(answer);
        await app.StartAsync();
        return app;
    }

    private static HttpClient Client(WebApplication server) => new() { BaseAddress = new Uri(server.Urls.Single()) };

    // The units and the counts are both lists; the other answers are objects.
    private static bool IsUnits(HttpContext context) => context.Request.Path.Value!.EndsWith("units", StringComparison.Ordinal);

    private static Task AnswerAsync(HttpContext context)
    {
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(IsUnits(context) ? InstantAnswers.Units : InstantAnswers.Other);
    }

    private sealed class InstantAnswers : HttpMessageHandler
    {
        public const string Units = """[{"id":"0199a4f0-0000-7000-8001-000000000001"}]""";
        public const string Other = """{"id":"0199a4f0-0000-7000-8000-000000000001","items":[{"id":"0199a4f0-0000-7000-8000-000000000001"}]}""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath.EndsWith("units", StringComparison.Ordinal) ? Units : Other, System.Text.Encoding.UTF8, "application/json"),
            });
    }
}