using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Messaging;

/// <summary>
/// C9 Lab 2: writes an outbox row with SQL on the caller's context, so it joins whatever transaction that context has open.
/// For a context whose model can't map the outbox entity (Payments: its model lives in HomeBuild.Payments.Infrastructure).
/// </summary>
public static class OutboxWriter
{
    public static Task AddAsync(DbContext db, string schema, OutboxMessage message, CancellationToken cancellationToken) =>
#pragma warning disable EF1002 // The schema is a constant of the caller, never input; the values are parameters.
        db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {schema}.outbox_messages (id, type, payload, tenant_id, occurred_at, attempts) VALUES ({{0}}, {{1}}, {{2}}::jsonb, {{3}}, {{4}}, 0)",
            [message.Id, message.Type, message.Payload, message.TenantId, message.OccurredAt], cancellationToken);
#pragma warning restore EF1002
}
