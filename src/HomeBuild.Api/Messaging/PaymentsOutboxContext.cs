using HomeBuild.Messaging;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Messaging;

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