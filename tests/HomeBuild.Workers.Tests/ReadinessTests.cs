using System.Text.Json;

using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace HomeBuild.Workers.Tests;

/// <summary>A worker that isn't ready leaves its messages in the queue.</summary>
[ClassDataSource<WorkerFixture>(Shared = SharedType.PerTestSession)]
public sealed class ReadinessTests(WorkerFixture fixture)
{
    private const string Queue = "homebuild-contracts";
    private static readonly Guid Tenant = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");

    private static HealthReport Report(HealthStatus status) => new(new Dictionary<string, HealthReportEntry>
    {
        ["database"] = new(status, null, TimeSpan.Zero, null, null),
    }, TimeSpan.Zero);

    [Test]
    public async Task Worker_stops_receiving_when_not_ready(CancellationToken cancellationToken)
    {
        var readiness = new ReadinessCache();
        await readiness.PublishAsync(Report(HealthStatus.Unhealthy), cancellationToken);
        await using var worker = await fixture.NewWorkerAsync(readiness: readiness);
        await worker.Bus.PublishAsync(Guid.CreateVersion7(), MessageTypes.DepositPaid, JsonSerializer.Serialize(
            new DepositPaidMessage(Tenant, Guid.CreateVersion7(), Guid.CreateVersion7(), 100_000, "gbp", "cs_test", DateTimeOffset.UtcNow),
            MessageJson.Options), traceParent: null, cancellationToken);

        await worker.Consumer.StartAsync(cancellationToken);
        // Asserting that nothing happens needs a span of time: twice the cache's one-second check. A ready consumer takes
        // the message within milliseconds (ContractConsumerTests).
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        await Assert.That(worker.Bus.Waiting(Queue)).IsEqualTo(1);
        await Assert.That(worker.Bus.InFlight(Queue)).IsEqualTo(0);

        // Ready again: it receives and processes the message that waited.
        await readiness.PublishAsync(Report(HealthStatus.Healthy), cancellationToken);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (await worker.CountAsync("contracts") == 0 && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(100, cancellationToken);
        }

        await worker.Consumer.StopAsync(cancellationToken);
        await Assert.That(await worker.CountAsync("contracts")).IsEqualTo(1L);
        await Assert.That(worker.Bus.Waiting(Queue)).IsEqualTo(0);
    }
}