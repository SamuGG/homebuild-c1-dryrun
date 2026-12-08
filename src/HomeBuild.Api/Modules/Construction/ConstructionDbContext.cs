using HomeBuild.Api.Messaging;
using HomeBuild.Messaging;
using HomeBuild.Api.Modules.Construction.Diary;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>C7 Lab 1: Construction's tables, in schema <c>construction</c>: one build-progress row per unit.</summary>
internal sealed class ConstructionDbContext(DbContextOptions<ConstructionDbContext> options, ITenantContext? tenant = null) : DbContext(options), ITenantScopedContext, IHasOutbox
{
    // Read when used, not when the context is built: C7 Lab 4's SiteAccessHandler needs this context, and the
    // authorization middleware builds handlers before TenantMiddleware has set the tenant.
    public bool FilterByTenant => tenant?.TenantId is not null;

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

    public DbSet<SiteAssignment> SiteAssignments => Set<SiteAssignment>();

    public DbSet<MilestoneAudit> MilestoneAudit => Set<MilestoneAudit>();

    public DbSet<DiaryEntry> DiaryEntries => Set<DiaryEntry>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public string OutboxSchema => "construction";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("construction");
        modelBuilder.AddOutbox();
        modelBuilder.Entity<BuildProgress>(b =>
        {
            b.ToTable("build_progress");
            b.HasKey(x => x.UnitId);
            b.HasTenant(this);
            b.Property(x => x.UnitId).HasConversion(id => id.Value, value => new UnitId(value));
            b.Property(x => x.DevelopmentId).HasConversion(id => id.Value, value => new DevelopmentId(value));
            b.HasIndex(x => x.DevelopmentId);
            b.Ignore(x => x.DomainEvents);
            // The milestones live in the aggregate's row as jsonb, so one xmin versions the whole aggregate.
            // C7 Lab 3: mapped on the public property, so specifications can query it; EF Core fills the private list.
            b.ComplexCollection(x => x.Milestones, m =>
            {
                m.HasField("milestones");
                m.ToJson();
                m.Property(x => x.Milestone).HasConversion<string>();
                m.Property(x => x.Status).HasConversion<string>();
            });
            // C9 Lab 2: the shadow xmin token was named "Version"; the aggregate's own Version (every change +1) takes the name.
            b.Property<uint>("RowVersion").IsRowVersion();
        });

        // C7 Lab 4: which site manager works on which development.
        modelBuilder.Entity<SiteAssignment>(a =>
        {
            a.ToTable("site_assignments");
            a.HasKey(x => new { x.SiteManager, x.DevelopmentId });
            a.HasTenant(this);
            a.Property(x => x.SiteManager).HasMaxLength(64);
            a.Property(x => x.DevelopmentId).HasConversion(id => id.Value, value => new DevelopmentId(value));
        });

        modelBuilder.Entity<MilestoneAudit>(a =>
        {
            a.ToTable("milestone_audit");
            a.HasKey(x => x.Id);
            a.HasTenant(this);
            a.Property(x => x.UnitId).HasConversion(id => id.Value, value => new UnitId(value));
            a.Property(x => x.Milestone).HasConversion<string>().HasMaxLength(32);
            a.Property(x => x.Action).HasMaxLength(16);
            a.Property(x => x.Actor).HasMaxLength(64);
            a.Property(x => x.Reason).HasMaxLength(500);
            a.HasIndex(x => x.UnitId);
        });

        modelBuilder.Entity<DiaryEntry>(d =>
        {
            d.ToTable("diary_entries");
            d.HasKey(x => x.Id);
            d.HasTenant(this);
            d.Property(x => x.UnitId).HasConversion(id => id.Value, value => new UnitId(value));
            d.Property(x => x.Text).HasMaxLength(4000);
            d.Property(x => x.Weather).HasMaxLength(100);
            d.Property(x => x.WrittenBy).HasMaxLength(64);
            d.HasIndex(x => x.UnitId);
        });
    }
}