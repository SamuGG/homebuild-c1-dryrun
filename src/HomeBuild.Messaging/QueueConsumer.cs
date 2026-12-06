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
}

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

            try
            {
                // In flight: finish it even if shutdown starts meanwhile (the host's shutdown timeout bounds it).
                await HandleAsync(message, CancellationToken.None);
                await queues.DeleteAsync(Options.Queue, message.ReceiptHandle, CancellationToken.None);
            }
            catch (Exception e)
            {
                HandleFailed(logger, e, Options.Queue, message.MessageId, message.ReceiveCount);
            }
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Processing message {MessageId} from {Queue} failed (receive {ReceiveCount}); it will be received again")]
    private static partial void HandleFailed(ILogger logger, Exception exception, string queue, Guid messageId, int receiveCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Releasing message {MessageId} failed; it reappears after the visibility timeout")]
    private static partial void ReleaseFailed(ILogger logger, Exception exception, Guid messageId);
}
