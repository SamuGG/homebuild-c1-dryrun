using HomeBuild.Domain;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>Catalogue's tables, in schema <c>catalogue</c>.</summary>
internal sealed class CatalogueDbContext(DbContextOptions<CatalogueDbContext> options) : DbContext(options)
{
    public DbSet<Development> Developments => Set<Development>();

    public DbSet<Unit> Units => Set<Unit>();

    public DbSet<UnitPrice> UnitPrices => Set<UnitPrice>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("catalogue");

        modelBuilder.Entity<Development>(d =>
        {
            d.HasKey(x => x.Id);
            d.Property(x => x.Id).HasConversion(id => id.Value, value => new DevelopmentId(value));
            d.Property(x => x.Name).HasMaxLength(200);
            d.Property(x => x.DepositStrategy).HasMaxLength(20);
            d.HasMany(x => x.Units).WithOne().HasForeignKey(u => u.DevelopmentId);
            d.HasMany(x => x.PriceHistory).WithOne().HasForeignKey("DevelopmentId").IsRequired(false);
        });

        modelBuilder.Entity<Unit>(u =>
        {
            u.HasKey(x => x.Id);
            u.Property(x => x.Id).HasConversion(id => id.Value, value => new UnitId(value));
            u.Property(x => x.DevelopmentId).HasConversion(id => id.Value, value => new DevelopmentId(value));
            u.Property(x => x.PlotNumber);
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
            // Availability belongs to Sales (C2 ADR-0005's split): Catalogue asks IUnitAvailability.
            u.Ignore(x => x.Status);
            u.HasIndex(x => x.DevelopmentId);
            // C3 Lab 5: name, description and a full-text vector, as shadow properties (the domain stays EF- and Npgsql-free).
            u.Property<string>("Name").HasMaxLength(200);
            u.Property<string>("Description").HasMaxLength(2000);
            u.Property<NpgsqlTsVector>("SearchVector").IsGeneratedTsVectorColumn("english", "Name", "Description");
            u.HasIndex("SearchVector").HasMethod("GIN");
        });

        modelBuilder.Entity<UnitPrice>(p =>
        {
            p.HasKey(x => x.Id);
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
