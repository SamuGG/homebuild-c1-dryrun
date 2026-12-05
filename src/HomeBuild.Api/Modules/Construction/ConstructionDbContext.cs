using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>C7 Lab 1: Construction's tables, in schema <c>construction</c>: one build-progress row per unit.</summary>
internal sealed class ConstructionDbContext(DbContextOptions<ConstructionDbContext> options, ITenantContext? tenant = null) : DbContext(options), ITenantScopedContext
{
    public bool FilterByTenant { get; } = tenant?.TenantId is not null;

    public Guid CurrentTenantId => tenant?.TenantId ?? Guid.Empty;

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        this.StampTenant(this);
        if (FilterByTenant)
        {
            Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        }

        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        this.StampTenant(this);
        if (FilterByTenant)
        {
            Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        }

        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public DbSet<BuildProgress> BuildProgress => Set<BuildProgress>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("construction");
        modelBuilder.Entity<BuildProgress>(b =>
        {
            b.ToTable("build_progress");
            b.HasKey(x => x.UnitId);
            b.HasTenant(this);
            b.Property(x => x.UnitId).HasConversion(id => id.Value, value => new UnitId(value));
            b.Property(x => x.DevelopmentId).HasConversion(id => id.Value, value => new DevelopmentId(value));
            b.HasIndex(x => x.DevelopmentId);
            // The milestones live in the aggregate's row as jsonb, so one xmin versions the whole aggregate.
            // Mapped through the private list: the public view is read-only, which EF Core can't fill.
            b.Ignore(x => x.Milestones);
            b.ComplexCollection<List<MilestoneProgress>, MilestoneProgress>("milestones", m =>
            {
                m.ToJson();
                m.Property(x => x.Milestone).HasConversion<string>();
                m.Property(x => x.Status).HasConversion<string>();
            });
            b.Property<uint>("Version").IsRowVersion();
        });
    }
}
