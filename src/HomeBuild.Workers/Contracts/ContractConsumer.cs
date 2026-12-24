using System.Text;
using System.Text.Json;

using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;
using HomeBuild.ServiceDefaults;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using Npgsql;

namespace HomeBuild.Workers.Contracts;

/// <summary>
/// <c>DepositPaid</c> → the contract pack (a PDF stub) in the bucket, a contract row and <c>ContractIssued</c> in
/// this schema's outbox. The PDF write can't join the transaction (no external call inside one), so it comes
/// first, under a key fixed by the reservation: a retry overwrites it. Then one transaction: inbox row, contract, outbox row.
/// A duplicate hits the inbox key (or the one-contract-per-reservation key) and changes nothing.
/// </summary>
internal sealed partial class ContractConsumer(IServiceScopeFactory scopes, IQueueClient queues, IContractDocuments documents,
    TimeProvider clock, IOptions<ContractOptions> options, ReadinessCache readiness, ILogger<ContractConsumer> logger)
    : QueueConsumer(queues, new QueueConsumerOptions(string.IsNullOrEmpty(options.Value.QueueUrl) ? "homebuild-contracts" : options.Value.QueueUrl)
    {
        Processors = options.Value.Processors,
        Buffer = options.Value.Processors,
        VisibilityTimeout = TimeSpan.FromSeconds(120), // the stack's contracts queue
        RetryBaseDelay = options.Value.RetryBaseDelay,
        WaitUntilReady = readiness.WaitUntilReadyAsync, // No receiving while not ready
    }, logger)
{
    public static string DocumentKey(Guid tenantId, Guid reservationId) => $"contracts/{tenantId}/{reservationId}.pdf";

    /// <summary>True when processed now; false when it was a duplicate. Internal for the tests.</summary>
    internal async Task<bool> ProcessAsync(ReceivedMessage message, CancellationToken cancellationToken)
    {
        var paid = Validate(message);
        using var span = ContractsTelemetry.StartIssueContract(paid);
        try
        {
            var issued = await IssueAsync(message, paid, cancellationToken);
            span?.SetTag(HomeBuildTelemetry.Outcome, issued ? "issued" : "duplicate");
            return issued;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            span.Fail(e);
            throw;
        }
    }

    private async Task<bool> IssueAsync(ReceivedMessage message, DepositPaidMessage paid, CancellationToken cancellationToken)
    {
        var key = DocumentKey(paid.TenantId, paid.ReservationId);
        await documents.PutAsync(key, ContractPdf(paid), cancellationToken);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ContractsDbContext>();
        var processed = await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // No token behind a message: the tenant comes from the message, before the contracts table (RLS) is touched.
            await db.Database.ExecuteSqlAsync($"SELECT set_config('app.tenant_id', {paid.TenantId.ToString()}, true)", ct);
            var now = clock.GetUtcNow();
            db.InboxMessages.Add(new InboxMessage { MessageId = message.MessageId, Type = message.Type, ProcessedAt = now });
            db.Contracts.Add(new ContractRow
            {
                Id = Guid.CreateVersion7(now),
                TenantId = paid.TenantId,
                ReservationId = paid.ReservationId,
                UnitId = paid.UnitId!.Value,
                DocumentKey = key,
                IssuedAt = now,
            });
            db.OutboxMessages.Add(OutboxMessage.Create(MessageTypes.ContractIssued, paid.TenantId,
                new ContractIssuedMessage(paid.TenantId, paid.ReservationId, paid.UnitId!.Value, key, now), now));
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                await transaction.RollbackAsync(ct);
                return false;
            }

            await transaction.CommitAsync(ct);
            return true;
        }, cancellationToken);

        if (processed)
        {
            ContractIssued(logger, paid.ReservationId, key);
        }
        else
        {
            Duplicate(logger, message.MessageId, paid.ReservationId);
        }

        return processed;
    }

    // A payload that can't be processed is permanent: no retry will fix it.
    private static DepositPaidMessage Validate(ReceivedMessage message)
    {
        DepositPaidMessage? paid;
        try
        {
            paid = JsonSerializer.Deserialize<DepositPaidMessage>(message.Body, MessageJson.Options);
        }
        catch (JsonException e)
        {
            throw new PermanentMessageException($"Not a DepositPaid message: {e.Message}");
        }

        return paid switch
        {
            null => throw new PermanentMessageException("Empty DepositPaid message."),
            { TenantId: var t } when t == Guid.Empty => throw new PermanentMessageException("DepositPaid without a tenant."),
            { ReservationId: var r } when r == Guid.Empty => throw new PermanentMessageException("DepositPaid without a reservation ID."),
            { UnitId: null } => throw new PermanentMessageException("DepositPaid without a unit ID."),
            { UnitId: var u } when u == Guid.Empty => throw new PermanentMessageException("DepositPaid without a unit ID."),
            _ => paid,
        };
    }

    protected override Task HandleAsync(ReceivedMessage message, CancellationToken cancellationToken) => ProcessAsync(message, cancellationToken);

    // A stub: enough of a PDF to open. The real pack is out of scope; what matters is where and when it's written.
    private static byte[] ContractPdf(DepositPaidMessage paid) => Encoding.ASCII.GetBytes(
        $"%PDF-1.4\n% HomeBuild contract pack\n% Reservation {paid.ReservationId}, unit {paid.UnitId}, deposit {paid.AmountMinor} {paid.Currency}\n%%EOF\n");

    [LoggerMessage(Level = LogLevel.Information, Message = "Contract issued for reservation {ReservationId} at {Key}")]
    private static partial void ContractIssued(ILogger logger, Guid reservationId, string key);

    [LoggerMessage(Level = LogLevel.Information, Message = "Duplicate message {MessageId} for reservation {ReservationId}: already processed, deleted without effect")]
    private static partial void Duplicate(ILogger logger, Guid messageId, Guid reservationId);
}