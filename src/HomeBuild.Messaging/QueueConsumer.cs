using System.Threading.Channels;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HomeBuild.Messaging;

/// <summary>How a consumer reads its queue (C9 Lab 3).</summary>
public sealed record QueueConsumerOptions(string Queue)
{
    /// <summary>Messages processed at once; keep it below the database pool size.</summary>
    public int Processors { get; init; } = 4;

    /// <summary>Received messages waiting for a processor. Full, the receive loop stops receiving and the queue absorbs the burst.</summary>
    public int Buffer { get; init; } = 4;

    public TimeSpan LongPoll { get; init; } = TimeSpan.FromSeconds(20);

    public int MaxMessagesPerReceive { get; init; } = 10;

    /// <summary>C9 Lab 4: the queue's visibility timeout (the stack's). A message still in work at half of it is extended.</summary>
    public TimeSpan VisibilityTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>C9 Lab 4: transient retries wait BaseDelay × 2^(receives − 1), at most MaxDelay (SQS allows 12 hours).</summary>
    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan RetryMaxDelay { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// C11 Lab 5: awaited before every receive; returns once the host is ready (its readiness checks pass). Until then the
    /// consumer receives nothing, and messages wait in the queue instead of failing against a database that is down.
    /// Null: always ready.
    /// </summary>
    public Func<CancellationToken, Task>? WaitUntilReady { get; init; }

    public TimeSpan RetryDelay(int receiveCount) =>
        TimeSpan.FromTicks(Math.Min(RetryMaxDelay.Ticks, RetryBaseDelay.Ticks * (1L << Math.Clamp(receiveCount - 1, 0, 20))));
}

/// <summary>
/// C9 Lab 4: a message that can never succeed (it fails validation). The consumer releases it at once, so it spends its five
/// receives quickly and reaches the DLQ in seconds; retrying it with backoff would only delay that.
/// </summary>
public sealed class PermanentMessageException(string message) : Exception(message);

/// <summary>
/// C9 Lab 3: one queue, read by a long-poll receive loop into a bounded channel and processed by a fixed number of
/// processors. A message is deleted only after <see cref="HandleAsync"/> returns (its transaction committed); a failure leaves
/// it to reappear after the visibility timeout. On shutdown: stop receiving, finish what is in flight, and release what is
/// buffered (visibility 0) so it doesn't stay hidden for the whole timeout.
/// </summary>
public abstract partial class QueueConsumer(IQueueClient queues, QueueConsumerOptions options, ILogger logger) : BackgroundService
{
    protected QueueConsumerOptions Options { get; } = options;

    /// <summary>Process one message. Return normally only once its effects are committed: the caller then deletes it.</summary>
    protected abstract Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var buffer = Channel.CreateBounded<ReceivedMessage>(new BoundedChannelOptions(Options.Buffer)
        {
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
        var processors = Enumerable.Range(0, Options.Processors).Select(_ => ProcessAsync(buffer.Reader, stoppingToken)).ToList();
        try
        {
            await ReceiveAsync(buffer.Writer, stoppingToken);
        }
        finally
        {
            buffer.Writer.TryComplete();
            await Task.WhenAll(processors);
        }
    }

    private async Task ReceiveAsync(ChannelWriter<ReceivedMessage> buffer, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<ReceivedMessage> received;
            try
            {
                if (Options.WaitUntilReady is { } waitUntilReady)
                {
                    await waitUntilReady(stoppingToken);
                }

                received = await queues.ReceiveAsync(Options.Queue, Options.MaxMessagesPerReceive, Options.LongPoll, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                ReceiveFailed(logger, e, Options.Queue);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
                continue;
            }

            for (var i = 0; i < received.Count; i++)
            {
                try
                {
                    // Waits while every processor is busy and the buffer is full: back-pressure, not memory.
                    await buffer.WriteAsync(received[i], stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    // Shutting down with part of the last poll unbuffered: release it now.
                    foreach (var unbuffered in received.Skip(i))
                    {
                        await ReleaseAsync(unbuffered);
                    }

                    return;
                }
            }
        }
    }

    private async Task ProcessAsync(ChannelReader<ReceivedMessage> buffer, CancellationToken stoppingToken)
    {
        await foreach (var message in buffer.ReadAllAsync(CancellationToken.None))
        {
            if (stoppingToken.IsCancellationRequested)
            {
                await ReleaseAsync(message); // buffered, not started: someone else can take it now
                continue;
            }

            // In flight: finish it even if shutdown starts meanwhile (the host's shutdown timeout bounds it). Lab 4: while it works,
            // keep it hidden, so a slow message isn't handed to a second processor when the visibility timeout runs out.
            using var span = MessagingTelemetry.StartProcess(message, Options.Queue); // C11 Lab 6
            using var heartbeat = new CancellationTokenSource();
            var extending = ExtendWhileWorkingAsync(message, heartbeat.Token);
            try
            {
                await HandleAsync(message, CancellationToken.None);
                await heartbeat.CancelAsync();
                await extending;
                await queues.DeleteAsync(Options.Queue, message.ReceiptHandle, CancellationToken.None);
            }
            catch (PermanentMessageException e)
            {
                await heartbeat.CancelAsync();
                await extending;
                span?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, e.Message);
                PermanentFailure(logger, Options.Queue, message.MessageId, message.ReceiveCount, e.Message);
                await ReleaseAsync(message); // straight back: five quick receives, then the DLQ
            }
            catch (Exception e)
            {
                await heartbeat.CancelAsync();
                await extending;
                span?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, e.GetType().Name);
                var delay = Options.RetryDelay(message.ReceiveCount);
                HandleFailed(logger, e, Options.Queue, message.MessageId, message.ReceiveCount, delay);
                await HideAsync(message, delay); // transient: back off, then let it reappear
            }
        }
    }

    private async Task ExtendWhileWorkingAsync(ReceivedMessage message, CancellationToken done)
    {
        var half = Options.VisibilityTimeout / 2;
        try
        {
            while (true)
            {
                await Task.Delay(half, done);
                await queues.ChangeVisibilityAsync(Options.Queue, message.ReceiptHandle, Options.VisibilityTimeout, CancellationToken.None);
                Extended(logger, message.MessageId, Options.VisibilityTimeout);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            ReleaseFailed(logger, e, message.MessageId);
        }
    }

    private async Task HideAsync(ReceivedMessage message, TimeSpan delay)
    {
        try
        {
            await queues.ChangeVisibilityAsync(Options.Queue, message.ReceiptHandle, delay, CancellationToken.None);
        }
        catch (Exception e)
        {
            ReleaseFailed(logger, e, message.MessageId);
        }
    }

    private async Task ReleaseAsync(ReceivedMessage message)
    {
        try
        {
            await queues.ChangeVisibilityAsync(Options.Queue, message.ReceiptHandle, TimeSpan.Zero, CancellationToken.None);
        }
        catch (Exception e)
        {
            ReleaseFailed(logger, e, message.MessageId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Receiving from {Queue} failed")]
    private static partial void ReceiveFailed(ILogger logger, Exception exception, string queue);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Processing message {MessageId} from {Queue} failed (receive {ReceiveCount}); retrying in {Delay}")]
    private static partial void HandleFailed(ILogger logger, Exception exception, string queue, Guid messageId, int receiveCount, TimeSpan delay);

    [LoggerMessage(Level = LogLevel.Error, Message = "Message {MessageId} from {Queue} can never succeed (receive {ReceiveCount}): {Reason}; released for the DLQ")]
    private static partial void PermanentFailure(ILogger logger, string queue, Guid messageId, int receiveCount, string reason);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Message {MessageId} still in work: visibility extended by {Timeout}")]
    private static partial void Extended(ILogger logger, Guid messageId, TimeSpan timeout);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Releasing message {MessageId} failed; it reappears after the visibility timeout")]
    private static partial void ReleaseFailed(ILogger logger, Exception exception, Guid messageId);
}