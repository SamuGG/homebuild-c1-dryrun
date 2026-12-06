using System.Globalization;
using HomeBuild.Domain;
using HomeBuild.Api.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>Sales' tables, in schema <c>sales</c>: its own copy of each unit (with availability) and the reservations.</summary>
internal sealed class SalesDbContext(DbContextOptions<SalesDbContext> options, ITenantContext? tenant = null) : DbContext(options), ITenantScopedContext, HomeBuild.Api.Messaging.IHasOutbox
{
    // C3 Lab 7: a context built with a tenant filters and stamps rows by it, and runs every save in a transaction
    // (the transaction interceptor sets app.tenant_id there). One built without (design time, test set-up) does neither.
    public bool FilterByTenant { get; } = tenant?.TenantId is not null;

    public Guid CurrentTenantId => tenant?.TenantId ?? Guid.Empty;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        this.StampTenant(this);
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
        if (FilterByTenant)
        {
            Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        }

        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public DbSet<Unit> Units => Set<Unit>();

    public DbSet<Reservation> Reservations => Set<Reservation>();

    public DbSet<HomeBuild.Api.Messaging.OutboxMessage> OutboxMessages => Set<HomeBuild.Api.Messaging.OutboxMessage>();

    public string OutboxSchema => "sales";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("sales");
        HomeBuild.Api.Messaging.OutboxModel.AddOutbox(modelBuilder);

        modelBuilder.Entity<Unit>(u =>
        {
            u.HasKey(x => x.Id);
            u.HasTenant(this);
            u.Property(x => x.Id).HasConversion(id => id.Value, value => new UnitId(value));
            u.Property(x => x.DevelopmentId).HasConversion(id => id.Value, value => new DevelopmentId(value));
            u.Property(x => x.PlotNumber);
            u.ComplexProperty(x => x.Price, m =>
            {
                m.Property(x => x.Amount).HasPrecision(12, 2);
                m.Property(x => x.Currency).HasMaxLength(3);
            });
            u.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            u.Ignore(x => x.Specification); // Catalogue owns the specification
            // C3 Lab 3: optimistic concurrency on PostgreSQL's xmin (no schema change), as a shadow property.
            u.Property<uint>("Version").IsRowVersion();
            // C3 Lab 6: units by development and status; both are equality filters, development first as the more selective.
            u.HasIndex(x => new { x.DevelopmentId, x.Status });
        });

        modelBuilder.Entity<Reservation>(r =>
        {
            r.HasKey(x => x.Id);
            r.HasTenant(this);
            r.Property(x => x.Id).HasConversion(id => id.Value, value => new ReservationId(value));
            r.Property(x => x.UnitId).HasConversion(id => id.Value, value => new UnitId(value));
            r.Property(x => x.BuyerId).HasConversion(id => id.Value, value => new BuyerId(value));
            r.ComplexProperty(x => x.Deposit, m =>
            {
                m.Property(x => x.Amount).HasPrecision(12, 2);
                m.Property(x => x.Currency).HasMaxLength(3);
            });
            r.Property(x => x.ReservedAt);
            r.Property(x => x.ExpiresAt);
            r.Property(x => x.State)
                .HasConversion(state => StateCodec.Write(state), text => StateCodec.Read(text))
                .HasMaxLength(60);
            // Lab 3's partial unique index reads this: the state's kind, kept by PostgreSQL itself.
            r.Property<string>("Status").HasMaxLength(20)
                .HasComputedColumnSql("lower(split_part(state, '|', 1))", stored: true);
            // C3 Lab 3: at most one active reservation per unit, whatever the code does.
            r.HasIndex(x => x.UnitId).IsUnique().HasFilter("status IN ('held', 'confirmed')");
            // C3 Lab 6: held reservations expiring soon. Partial on status = 'held' (about 1 row in 20), keyed by expires_at for the range and the sort.
            r.HasIndex(x => x.ExpiresAt).HasDatabaseName("ix_reservations_expires_at_held").HasFilter("status = 'held'");
            // C3 Lab 6: a buyer's reservations, newest first. buyer_id (equality) leads; reserved_at DESC serves the ORDER BY without a sort.
            r.HasIndex(x => new { x.BuyerId, x.ReservedAt }).IsDescending(false, true);
        });
    }
}

/// <summary>Stores a reservation state as <c>Kind|timestamp</c>, for example <c>Held|2026-12-07T10:00:00.0000000+00:00</c>.</summary>
internal static class StateCodec
{
    public static string Write(ReservationState state) => state switch
    {
        Held h => $"Held|{h.ExpiresAt:O}",
        Expired e => $"Expired|{e.At:O}",
        Confirmed c => $"Confirmed|{c.DepositPaidAt:O}",
        Cancelled c => $"Cancelled|{c.At:O}",
    };

    public static ReservationState Read(string text)
    {
        var parts = text.Split('|');
        var at = DateTimeOffset.Parse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        return parts[0] switch
        {
            "Held" => new Held(at),
            "Expired" => new Expired(at),
            "Confirmed" => new Confirmed(at),
            "Cancelled" => new Cancelled(at),
            _ => throw new InvalidOperationException($"Unknown reservation state '{parts[0]}'."),
        };
    }
}
