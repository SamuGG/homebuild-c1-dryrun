using System.Text.Json;

using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;
using HomeBuild.Workers.Contracts;

using Npgsql;

namespace HomeBuild.Workers.Tests;

/// <summary>The contract consumer, on the in-memory bus.</summary>
[ClassDataSource<WorkerFixture>(Shared = SharedType.PerTestSession)]
public sealed class ContractConsumerTests(WorkerFixture fixture)
{
    private const string Queue = "homebuild-contracts";
    private static readonly Guid Tenant = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");

    private static string DepositPaid(Guid reservation) => JsonSerializer.Serialize(
        new DepositPaidMessage(Tenant, reservation, Guid.CreateVersion7(), 100_000, "gbp", "cs_test", DateTimeOffset.UtcNow), MessageJson.Options);

    private static async Task PublishAsync(InMemoryMessageBus bus, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await bus.PublishAsync(Guid.CreateVersion7(), MessageTypes.DepositPaid, DepositPaid(Guid.CreateVersion7()), traceParent: null, CancellationToken.None);
        }
    }

    [Test]
    public async Task Duplicate_message_is_processed_once(CancellationToken cancellationToken)
    {
        await using var worker = await fixture.NewWorkerAsync();
        var message = new ReceivedMessage("r1", Guid.CreateVersion7(), MessageTypes.DepositPaid, DepositPaid(Guid.CreateVersion7()), 1);

        var first = await worker.Consumer.ProcessAsync(message, cancellationToken);
        var second = await worker.Consumer.ProcessAsync(message with { ReceiptHandle = "r2", ReceiveCount = 2 }, cancellationToken);

        await Assert.That((first, second)).IsEqualTo((true, false));
        await Assert.That(await worker.CountAsync("inbox_messages")).IsEqualTo(1L);
        await Assert.That(await worker.CountAsync("contracts")).IsEqualTo(1L);
        await Assert.That(await worker.CountAsync("outbox_messages")).IsEqualTo(1L);
        await Assert.That(worker.Documents.Objects).Count().IsEqualTo(1); // the second write overwrote the same key
    }

    [Test]
    public async Task Message_not_deleted_when_processing_fails(CancellationToken cancellationToken)
    {
        await using var worker = await fixture.NewWorkerAsync();
        var attempts = 0;
        worker.Documents.Fail = _ => { Interlocked.Increment(ref attempts); return new TimeoutException("S3 timed out."); };
        await PublishAsync(worker.Bus, 1);

        await worker.Consumer.StartAsync(cancellationToken);
        await Eventually(() => Volatile.Read(ref attempts) > 0, cancellationToken);
        await worker.Consumer.StopAsync(cancellationToken);

        // Still held by the failed receive (it reappears after the visibility timeout); nothing committed.
        await Assert.That(worker.Bus.Deleted).IsEqualTo(0);
        await Assert.That(worker.Bus.InFlight(Queue)).IsEqualTo(1);
        await Assert.That(await worker.CountAsync("inbox_messages")).IsEqualTo(0L);
    }

    [Test]
    public async Task Shutdown_finishes_in_flight_work(CancellationToken cancellationToken)
    {
        var gate = new GatedDocuments();
        await using var worker = await fixture.NewWorkerAsync(processors: 1, documents: gate);
        await PublishAsync(worker.Bus, 10);

        await worker.Consumer.StartAsync(cancellationToken);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken); // one message in flight, the rest received
        var stopping = worker.Consumer.StopAsync(CancellationToken.None);
        gate.Release.SetResult();
        await stopping;

        // The in-flight message finished and was deleted; the other nine went straight back to the queue.
        await Assert.That(await worker.CountAsync("contracts")).IsEqualTo(1L);
        await Assert.That(worker.Bus.Deleted).IsEqualTo(1);
        await Assert.That(worker.Bus.InFlight(Queue)).IsEqualTo(0);
        await Assert.That(worker.Bus.Waiting(Queue)).IsEqualTo(9);
    }

    [Test]
    public async Task Burst_of_1000_messages_respects_channel_bound(CancellationToken cancellationToken)
    {
        var counting = new CountingDocuments();
        await using var worker = await fixture.NewWorkerAsync(processors: 4, documents: counting);
        await PublishAsync(worker.Bus, 1000);
        var maxInFlight = 0;
        var maxConnections = 0L;

        await worker.Consumer.StartAsync(cancellationToken);
        while (await worker.CountAsync("contracts") < 1000)
        {
            maxInFlight = Math.Max(maxInFlight, worker.Bus.InFlight(Queue));
            maxConnections = Math.Max(maxConnections, await AppConnectionsAsync(worker.OwnerConnectionString));
            await Task.Delay(20, cancellationToken);
        }

        await worker.Consumer.StopAsync(cancellationToken);

        // The queue holds the burst: at most 4 processing, 4 buffered and one receive (10) waiting for buffer space.
        await Assert.That(counting.MaxConcurrent).IsLessThanOrEqualTo(4);
        await Assert.That(maxInFlight).IsLessThanOrEqualTo(4 + 4 + 10);
        // Database connections stay within the processors (the pool would allow 100).
        await Assert.That(maxConnections).IsLessThanOrEqualTo(4L);
        await Assert.That(worker.Bus.Deleted).IsEqualTo(1000);
    }

    private static async Task<long> AppConnectionsAsync(string ownerConnectionString)
    {
        await using var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND usename = 'homebuild_app'", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task Eventually(Func<bool> condition, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, cancellationToken);
        }
    }

    /// <summary>The first write waits until released: a message caught in flight.</summary>
    private sealed class GatedDocuments : IContractDocuments
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task PutAsync(string key, byte[] content, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Release.Task;
        }
    }

    private sealed class CountingDocuments : IContractDocuments
    {
        private int current;
        private int max;

        public int MaxConcurrent => Volatile.Read(ref max);

        public async Task PutAsync(string key, byte[] content, CancellationToken cancellationToken)
        {
            var now = Interlocked.Increment(ref current);
            int seen;
            while (now > (seen = Volatile.Read(ref max)) && Interlocked.CompareExchange(ref max, now, seen) != seen)
            {
            }

            await Task.Delay(1, cancellationToken);
            Interlocked.Decrement(ref current);
        }
    }
}