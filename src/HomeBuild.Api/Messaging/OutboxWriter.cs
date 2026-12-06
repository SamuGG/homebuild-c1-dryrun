using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Messaging;

/// <summary>
/// C9 Lab 2: writes an outbox row with SQL on the caller's context, so it joins whatever transaction that context has open.
/// For Payments, whose EF model lives in HomeBuild.Payments.Infrastructure and can't map the API's outbox entity.
/// </summary>
internal static class OutboxWriter
{
    public static Task AddAsync(DbContext db, string schema, OutboxMessage message, CancellationToken cancellationToken) =>
#pragma warning disable EF1002 // The schema is a constant of the caller, never input; the values are parameters.
        db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {schema}.outbox_messages (id, type, payload, tenant_id, occurred_at, attempts) VALUES ({{0}}, {{1}}, {{2}}::jsonb, {{3}}, {{4}}, 0)",
            [message.Id, message.Type, message.Payload, message.TenantId, message.OccurredAt], cancellationToken);
#pragma warning restore EF1002
}

/// <summary>Payments' outbox for the relay: the table is created by a hand-written migration (PaymentsOutbox).</summary>
internal sealed class PaymentsOutboxContext(DbContextOptions<PaymentsOutboxContext> options) : DbContext(options), IHasOutbox
{
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public string OutboxSchema => "payments";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("payments");
        modelBuilder.AddOutbox();
    }
}
