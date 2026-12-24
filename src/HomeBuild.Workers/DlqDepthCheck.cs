using HomeBuild.Messaging;
using HomeBuild.Workers.Contracts;

using Microsoft.Extensions.Options;

namespace HomeBuild.Workers;

/// <summary>
/// Logs each consumer's DLQ depth every five minutes, as a warning when it isn't empty.
/// The worker role may read the contracts DLQ's attributes and nothing else of it.
/// </summary>
internal sealed partial class DlqDepthCheck(IQueueClient queues, IOptions<ContractOptions> options, TimeProvider clock, ILogger<DlqDepthCheck> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var dlq = string.IsNullOrEmpty(options.Value.QueueUrl) ? "homebuild-contracts-dlq" : options.Value.QueueUrl + "-dlq";
        using var timer = new PeriodicTimer(Interval, clock);
        do
        {
            try
            {
                using var poll = MessagingTelemetry.StartPoll("dlq depth");
                var depth = await queues.ApproximateDepthAsync(dlq, stoppingToken);
                if (depth > 0)
                {
                    NotEmpty(logger, dlq, depth);
                }
                else
                {
                    Empty(logger, dlq);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                CheckFailed(logger, e, dlq);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "DLQ {Queue} holds about {Depth} message(s): investigate, fix, then redrive or discard (docs/messaging.md)")]
    private static partial void NotEmpty(ILogger logger, string queue, int depth);

    [LoggerMessage(Level = LogLevel.Information, Message = "DLQ {Queue} is empty")]
    private static partial void Empty(ILogger logger, string queue);

    [LoggerMessage(Level = LogLevel.Error, Message = "Reading the depth of {Queue} failed")]
    private static partial void CheckFailed(ILogger logger, Exception exception, string queue);
}