using System.Collections.Concurrent;
using System.Text.Json;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;
using HomeBuild.Workers.Contracts;

namespace HomeBuild.Workers.Tests;

/// <summary>C9 Lab 4: transient failures back off; permanent ones reach the DLQ quickly; a redrive after the fix processes once.</summary>
[ClassDataSource<WorkerFixture>(Shared = SharedType.PerTestSession)]
public sealed class RetryTests(WorkerFixture fixture)
{
    private const string Queue = "homebuild-contracts";
    private const string Dlq = "homebuild-contracts-dlq";
    private static readonly Guid Tenant = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");

    private static Task PublishAsync(InMemoryMessageBus bus, Guid? unitId) => bus.PublishAsync(Guid.CreateVersion7(), MessageTypes.DepositPaid,
        JsonSerializer.Serialize(new DepositPaidMessage(Tenant, Guid.CreateVersion7(), unitId, 100_000, "gbp", "cs_test", DateTimeOffset.UtcNow), MessageJson.Options),
        CancellationToken.None);

    [Test]
    public async Task Poison_message_reaches_DLQ_after_max_receives(CancellationToken cancellationToken)
    {
        await using var worker = await fixture.NewWorkerAsync();
        await PublishAsync(worker.Bus, unitId: null);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        await worker.Consumer.StartAsync(cancellationToken);
        await Eventually(() => worker.Bus.Waiting(Dlq) == 1, cancellationToken);
        await worker.Consumer.StopAsync(cancellationToken);

        // Released at once on each of its five receives (validation is permanent), so it is parked in well under a second, not
        // after five backed-off retries; nothing was written.
        await Assert.That(worker.Bus.Waiting(Dlq)).IsEqualTo(1);
        await Assert.That(clock.Elapsed).IsLessThan(TimeSpan.FromSeconds(5));
        await Assert.That(worker.Documents.Objects).IsEmpty();
        await Assert.That(await worker.CountAsync("inbox_messages")).IsEqualTo(0L);
    }

    [Test]
    public async Task Other_messages_keep_flowing_while_poison_retries(CancellationToken cancellationToken)
    {
        await using var worker = await fixture.NewWorkerAsync();
        await PublishAsync(worker.Bus, unitId: null);
        for (var i = 0; i < 20; i++)
        {
            await PublishAsync(worker.Bus, Guid.CreateVersion7());
        }

        await worker.Consumer.StartAsync(cancellationToken);
        await Eventually(() => worker.Bus.Deleted == 20 && worker.Bus.Waiting(Dlq) == 1, cancellationToken);
        await worker.Consumer.StopAsync(cancellationToken);

        await Assert.That(await worker.CountAsync("contracts")).IsEqualTo(20L);
        await Assert.That(worker.Bus.Waiting(Dlq)).IsEqualTo(1);
    }

    [Test]
    public async Task Transient_failure_backs_off_and_succeeds(CancellationToken cancellationToken)
    {
        var attempts = new ConcurrentQueue<DateTime>();
        await using var worker = await fixture.NewWorkerAsync(retryBaseDelay: TimeSpan.FromMilliseconds(200));
        worker.Documents.Fail = _ =>
        {
            attempts.Enqueue(DateTime.UtcNow);
            return attempts.Count <= 2 ? new TimeoutException("S3 timed out.") : null; // two timeouts, then S3 recovers
        };
        await PublishAsync(worker.Bus, Guid.CreateVersion7());

        await worker.Consumer.StartAsync(cancellationToken);
        await Eventually(() => worker.Bus.Deleted == 1, cancellationToken);
        await worker.Consumer.StopAsync(cancellationToken);

        // Waits of 200 ms, then 400 ms (doubling per receive), and processed once on the third receive.
        var at = attempts.ToArray();
        await Assert.That(at.Length).IsEqualTo(3);
        await Assert.That(at[1] - at[0]).IsGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(190));
        await Assert.That(at[2] - at[1]).IsGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(390));
        await Assert.That(await worker.CountAsync("contracts")).IsEqualTo(1L);
        await Assert.That(worker.Bus.Waiting(Dlq)).IsEqualTo(0);
    }

    [Test]
    public async Task Redriven_message_processes_once_after_fix(CancellationToken cancellationToken)
    {
        await using var worker = await fixture.NewWorkerAsync();
        // A bug: every contract write is rejected as invalid, so good messages are parked.
        worker.Documents.Fail = _ => new PermanentMessageException("Template missing (the bug).");
        for (var i = 0; i < 3; i++)
        {
            await PublishAsync(worker.Bus, Guid.CreateVersion7());
        }

        await worker.Consumer.StartAsync(cancellationToken);
        await Eventually(() => worker.Bus.Waiting(Dlq) == 3, cancellationToken);
        await Assert.That(worker.Bus.Waiting(Dlq)).IsEqualTo(3);

        // Fix the bug, then redrive: each processes once, and a second redrive finds nothing.
        worker.Documents.Fail = _ => null;
        await Assert.That(worker.Bus.Redrive(Queue)).IsEqualTo(3);
        await Eventually(() => worker.Bus.Deleted == 3, cancellationToken);
        await Assert.That(worker.Bus.Redrive(Queue)).IsEqualTo(0);
        await worker.Consumer.StopAsync(cancellationToken);

        await Assert.That(await worker.CountAsync("contracts")).IsEqualTo(3L);
        await Assert.That(await worker.CountAsync("inbox_messages")).IsEqualTo(3L);
        await Assert.That(worker.Documents.Objects).Count().IsEqualTo(3);
    }

    private static async Task Eventually(Func<bool> condition, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, cancellationToken);
        }
    }
}
