using System.Diagnostics;
using System.Text.Json;

using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;
using HomeBuild.Payments;

using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Messaging;

/// <summary>
/// Payments' stage payment due, from <c>MilestoneCompleted</c> on the payments queue.
/// Idempotent through the unique (unit, milestone) key: a redelivery records nothing new. A message is deleted
/// only after its work commits; a failure leaves it to reappear.
/// </summary>
internal sealed partial class PaymentsConsumer(IServiceScopeFactory scopes, IQueueClient queues, IOptions<MessagingOptions> options,
    ILogger<PaymentsConsumer> logger) : BackgroundService
{
    private string Queue => string.IsNullOrEmpty(options.Value.PaymentsQueueUrl) ? "homebuild-payments" : options.Value.PaymentsQueueUrl;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // On AWS the consumer needs the queue's URL; without it the API only publishes.
        if (options.Value.UsesAws && string.IsNullOrEmpty(options.Value.PaymentsQueueUrl))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<ReceivedMessage> messages;
            try
            {
                using var poll = MessagingTelemetry.StartPoll("queue");
                messages = await queues.ReceiveAsync(Queue, 10, TimeSpan.FromSeconds(20), stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                ReceiveFailed(logger, e);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                continue;
            }

            foreach (var message in messages)
            {
                using var span = MessagingTelemetry.StartProcess(message, Queue);
                try
                {
                    await HandleAsync(message, stoppingToken);
                    await queues.DeleteAsync(Queue, message.ReceiptHandle, stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    span?.SetStatus(ActivityStatusCode.Error, e.GetType().Name);
                    HandleFailed(logger, e, message.MessageId);
                }
            }
        }
    }

    public async Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        if (message.Type != MessageTypes.MilestoneCompleted)
        {
            return; // The filter policy sends nothing else; anything else is not ours.
        }

        var completed = JsonSerializer.Deserialize<MilestoneCompletedMessage>(message.Body, MessageJson.Options)
            ?? throw new InvalidOperationException("Empty MilestoneCompleted message.");
        await using var scope = scopes.CreateAsyncScope();
        // No token behind a message: the tenant comes from the message, before any table under row-level security is touched.
        scope.ServiceProvider.GetRequiredService<TenantContext>().TenantId = completed.TenantId;
        await scope.ServiceProvider.GetRequiredService<IStagePayments>().RecordDueAsync(
            new RecordStagePaymentDue(new UnitId(completed.UnitId), Enum.Parse<Milestone>(completed.Milestone), completed.CompletedAt), cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Receiving from the payments queue failed")]
    private static partial void ReceiveFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Payments consumer failed for message {MessageId}; it will be received again")]
    private static partial void HandleFailed(ILogger logger, Exception exception, Guid messageId);
}