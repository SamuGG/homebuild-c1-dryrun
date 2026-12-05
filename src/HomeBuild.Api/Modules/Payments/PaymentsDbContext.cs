using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Payments;

/// <summary>C7 Lab 5: a stage payment due, as stored. One row per unit and milestone, so recording twice is refused.</summary>
internal sealed record StagePaymentDueRow(UnitId UnitId, Milestone Milestone, decimal Amount, string Currency, DateTimeOffset DueFrom);

/// <summary>C7 Lab 5: Payments' tables, in schema <c>payments</c>.</summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options, ITenantContext? tenant = null) : DbContext(options), ITenantScopedContext
{
    public bool FilterByTenant => tenant?.TenantId is not null;

    public Guid CurrentTenantId => tenant?.TenantId ?? Guid.Empty;

    public DbSet<StagePaymentDueRow> StagePaymentsDue => Set<StagePaymentDueRow>();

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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("payments");
        modelBuilder.Entity<StagePaymentDueRow>(p =>
        {
            p.ToTable("stage_payments_due");
            p.HasKey(x => new { x.UnitId, x.Milestone });
            p.HasTenant(this);
            p.Property(x => x.UnitId).HasConversion(id => id.Value, value => new UnitId(value));
            p.Property(x => x.Milestone).HasConversion<string>().HasMaxLength(32);
            p.Property(x => x.Amount).HasPrecision(12, 2);
            p.Property(x => x.Currency).HasMaxLength(3);
        });
    }
}
