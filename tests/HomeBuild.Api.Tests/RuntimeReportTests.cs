using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace HomeBuild.Api.Tests;

[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class RuntimeReportTests(PostgresFixture postgres)
{
    [Test]
    public async Task Startup_logs_the_runtime_once_and_nothing_else_with_it()
    {
        using var factory = await postgres.NewApiAsync(b => b.ConfigureServices(s => s.AddFakeLogging()));
        using var client = factory.CreateClient();

        var record = await Assert.That(factory.Services.GetRequiredService<FakeLogCollector>().GetSnapshot().Where(r => r.Id.Id == 1200)).HasSingleItem();

        // The whole line is matched: anything added to it later, such as a setting's value, has to be allowed here first.
        await Assert.That(record!.Message).Matches(@"^Runtime: (workstation|server|server with DATAS) GC \(concurrent: (True|False)\), \d+ CPU\(s\), \d+ MiB of memory for the heap$");
        await Assert.That(record.Level).IsEqualTo(LogLevel.Information);
        await Assert.That(record.GetStructuredStateValue("Cpus")).IsEqualTo(Environment.ProcessorCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}