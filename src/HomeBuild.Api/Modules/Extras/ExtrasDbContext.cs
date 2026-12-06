using HomeBuild.Domain.Construction;
using HomeBuild.Messaging;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Extras;

/// <summary>
/// C10 Lab 1: an extra a development offers. Open from its unlock milestone until its close milestone completes. Two extras
/// with the same <see cref="ConflictGroup"/> can't both be chosen (Lab 2); <see cref="MaxQuantity"/> limits one extra.
/// </summary>
internal sealed class ExtraDefinition
{
    public Guid Id { get; init; }

    public Guid DevelopmentId { get; init; }

    public string Name { get; set; } = "";

    public string Category { get; init; } = "";

    public decimal Price { get; set; }

    public string Currency { get; init; } = "GBP";

    public Milestone UnlockMilestone { get; init; }

    public Milestone CloseMilestone { get; init; }

    public string? ConflictGroup { get; init; }

    public int MaxQuantity { get; init; } = 1;
}

/// <summary>
/// C10 Lab 1: Extras' read model of a unit's progress, built from <c>MilestoneCompleted</c> only: the latest milestone and
/// the build progress's version that produced it. Nothing else of Construction's is copied.
/// </summary>
internal sealed class UnitProgress
{
    public Guid UnitId { get; init; }

    public Guid? DevelopmentId { get; set; }

    public Milestone LatestMilestone { get; set; }

    public long Version { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>C10 Lab 1: Extras' tables, in schema <c>extras</c>, under row-level security; inbox and outbox are not tenant data.</summary>
internal sealed class ExtrasDbContext(DbContextOptions<ExtrasDbContext> options) : DbContext(options), IHasOutbox, IHasInbox
{
    public const string Schema = "extras";

    public DbSet<ExtraDefinition> Extras => Set<ExtraDefinition>();

    public DbSet<UnitProgress> UnitProgress => Set<UnitProgress>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    public string OutboxSchema => Schema;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.AddOutbox();
        modelBuilder.AddInbox();
        modelBuilder.Entity<ExtraDefinition>(e =>
        {
            e.ToTable("extra_definitions");
            e.HasKey(x => x.Id);
            e.Property<Guid>("TenantId").HasDefaultValueSql("NULLIF(current_setting('app.tenant_id', true), '')::uuid");
            e.HasIndex("TenantId");
            e.HasIndex(x => x.DevelopmentId);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Category).HasMaxLength(40);
            e.Property(x => x.Price).HasPrecision(12, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.UnlockMilestone).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.CloseMilestone).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ConflictGroup).HasMaxLength(40);
        });
        modelBuilder.Entity<UnitProgress>(p =>
        {
            p.ToTable("unit_progress");
            p.HasKey(x => x.UnitId);
            p.Property<Guid>("TenantId").HasDefaultValueSql("NULLIF(current_setting('app.tenant_id', true), '')::uuid");
            p.HasIndex("TenantId");
            p.Property(x => x.LatestMilestone).HasConversion<string>().HasMaxLength(32);
        });
    }
}
