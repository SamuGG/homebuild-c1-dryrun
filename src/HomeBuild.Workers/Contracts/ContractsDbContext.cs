using HomeBuild.Messaging;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Workers.Contracts;

/// <summary>A contract issued for a reservation: one per reservation, its pack at <see cref="DocumentKey"/> in C5's bucket.</summary>
internal sealed class ContractRow
{
    public Guid Id { get; init; }

    public Guid TenantId { get; init; }

    public Guid ReservationId { get; init; }

    public Guid UnitId { get; init; }

    public string DocumentKey { get; init; } = "";

    public DateTimeOffset IssuedAt { get; init; }
}

/// <summary>
/// C9 Lab 3: the worker host's only schema, <c>contracts</c>: contracts (row-level security, like every tenant table), and the
/// contract consumer's inbox and outbox (no row-level security: the relay reads every tenant's rows). The worker never
/// touches a module's tables.
/// </summary>
internal sealed class ContractsDbContext(DbContextOptions<ContractsDbContext> options) : DbContext(options), IHasInbox, IHasOutbox
{
    public DbSet<ContractRow> Contracts => Set<ContractRow>();

    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public string OutboxSchema => "contracts";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("contracts");
        modelBuilder.AddInbox();
        modelBuilder.AddOutbox();
        modelBuilder.Entity<ContractRow>(c =>
        {
            c.ToTable("contracts");
            c.HasKey(x => x.Id);
            c.HasIndex(x => x.ReservationId).IsUnique(); // one contract per reservation, whichever message asks
            c.HasIndex(x => x.TenantId);
            c.Property(x => x.DocumentKey).HasMaxLength(200);
        });
    }
}
