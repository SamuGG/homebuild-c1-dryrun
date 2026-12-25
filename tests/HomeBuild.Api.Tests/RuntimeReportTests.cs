using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace HomeBuild.Api.Tests;

[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class RuntimeReportTests(PostgresFixture postgres)
{
    [Test]
    public async Task The_built_api_asks_for_workstation_gc()
    {
        // The API's own file, copied beside the tests: it's what the image runs with.
        var file = Path.Combine(AppContext.BaseDirectory, "HomeBuild.Api.runtimeconfig.json");
        using var config = JsonDocument.Parse(await File.ReadAllTextAsync(file));

        var server = config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties").GetProperty("System.GC.Server").GetBoolean();

        await Assert.That(server).IsFalse(); // ADR-0021
    }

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