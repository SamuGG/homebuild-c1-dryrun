using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

using NpgsqlTypes;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>Catalogue's tables, in schema <c>catalogue</c>.</summary>
internal sealed class CatalogueDbContext(DbContextOptions<CatalogueDbContext> options, ITenantContext? tenant = null) : DbContext(options), ITenantScopedContext
{
    // A context built with a tenant filters and stamps rows by it, and runs every save in a transaction
    // (the transaction interceptor sets app.tenant_id there). One built without (design time, test set-up) does neither.
    public bool FilterByTenant => tenant?.TenantId is not null;

    public Guid CurrentTenantId => tenant?.TenantId ?? Guid.Empty;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        this.StampTenant(this);
        PlotReference.CopyToOldColumn(ChangeTracker);
        if (FilterByTenant)
        {
            // Every save gets a transaction, so the transaction interceptor can set app.tenant_id for it.
            Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        }

        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        this.StampTenant(this);
        PlotReference.CopyToOldColumn(ChangeTracker);
        if (FilterByTenant)
        {
            Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        }

        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public DbSet<Development> Developments => Set<Development>();

    public DbSet<Unit> Units => Set<Unit>();

    public DbSet<UnitPrice> UnitPrices => Set<UnitPrice>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("catalogue");

        modelBuilder.Entity<Development>(d =>
        {
            d.HasKey(x => x.Id);
            d.HasTenant(this);
            d.Property(x => x.Id).HasConversion(id => id.Value, value => new DevelopmentId(value));
            d.Property(x => x.Name).HasMaxLength(200);
            d.Property(x => x.DepositStrategy).HasMaxLength(20);
            d.Property(x => x.StageSchedule).HasMaxLength(20).HasDefaultValue("percentage");
            d.HasMany(x => x.Units).WithOne().HasForeignKey(u => u.DevelopmentId);
            d.HasMany(x => x.PriceHistory).WithOne().HasForeignKey("DevelopmentId").IsRequired(false);
        });

        modelBuilder.Entity<Unit>(u =>
        {
            u.HasKey(x => x.Id);
            u.HasTenant(this);
            u.Property(x => x.Id).HasConversion(id => id.Value, value => new UnitId(value));
            u.Property(x => x.DevelopmentId).HasConversion(id => id.Value, value => new DevelopmentId(value));
            // Switch (C13): plot_number is being renamed to plot_reference. Reads use plot_reference; every write still
            // sets plot_number too (SaveChanges), for the version before this one.
            u.Property(x => x.PlotNumber).HasColumnName("plot_reference");
            u.Property<int>(PlotReference.OldColumnProperty).HasColumnName("plot_number");
            u.ToTable(t => t.HasCheckConstraint("ck_units_plot_reference_matches", "plot_reference IS NOT NULL AND plot_reference = plot_number"));
            u.ComplexProperty(x => x.Price, m =>
            {
                m.Property(x => x.Amount).HasPrecision(12, 2);
                m.Property(x => x.Currency).HasMaxLength(3);
            });
            u.ComplexProperty(x => x.Specification, s =>
            {
                s.ToJson();
                s.Property(x => x.Bedrooms);
                s.Property(x => x.Bathrooms);
                s.Property(x => x.Balcony);
                s.PrimitiveCollection(x => x.Finishes);
            });
            // Availability belongs to Sales (ADR-0005): Catalogue asks IUnitAvailability.
            u.Ignore(x => x.Status);
            u.HasIndex(x => x.DevelopmentId);
            // Name, description and a full-text vector, as shadow properties (the domain stays EF- and Npgsql-free).
            u.Property<string>("Name").HasMaxLength(200);
            u.Property<string>("Description").HasMaxLength(2000);
            u.Property<NpgsqlTsVector>("SearchVector").IsGeneratedTsVectorColumn("english", "Name", "Description");
            u.HasIndex("SearchVector").HasMethod("GIN");
        });

        modelBuilder.Entity<UnitPrice>(p =>
        {
            p.HasKey(x => x.Id);
            p.HasTenant(this);
            p.Property(x => x.Id);
            p.Property(x => x.UnitId).HasConversion(id => id.Value, value => new UnitId(value));
            p.ComplexProperty(x => x.Price, m =>
            {
                m.Property(x => x.Amount).HasPrecision(12, 2);
                m.Property(x => x.Currency).HasMaxLength(3);
            });
            p.Property(x => x.ChangedAt);
            p.HasIndex(x => x.UnitId);
        });
    }
}