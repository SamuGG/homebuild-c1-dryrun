using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Payments.Infrastructure;

/// <summary>A stage payment as stored. One row per unit and milestone, so recording twice is refused.</summary>
internal sealed class StagePaymentRow
{
    public UnitId UnitId { get; init; }

    public Milestone Milestone { get; init; }

    public decimal Amount { get; init; }

    public string Currency { get; init; } = "";

    public DateTimeOffset DueFrom { get; init; }

    public DateTimeOffset? PaidAt { get; set; }

    public string? PaymentReference { get; set; }
}

/// <summary>
/// C7 Lab 6: Payments' tables, in schema <c>payments</c> (moved from the API's Lab 5 module). The host configures the
/// connection, naming and tenant interceptors; <c>tenant_id</c> defaults to the session's <c>app.tenant_id</c> and row-level
/// security filters rows, so this adapter needs nothing from the API's tenancy code.
/// </summary>
public sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    internal DbSet<StagePaymentRow> StagePayments => Set<StagePaymentRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema("payments");
        modelBuilder.Entity<StagePaymentRow>(p =>
        {
            p.ToTable("stage_payments_due");
            p.HasKey(x => new { x.UnitId, x.Milestone });
            p.Property<Guid>("TenantId").HasDefaultValueSql("NULLIF(current_setting('app.tenant_id', true), '')::uuid");
            p.HasIndex("TenantId");
            p.Property(x => x.UnitId).HasConversion(id => id.Value, value => new UnitId(value));
            p.Property(x => x.Milestone).HasConversion<string>().HasMaxLength(32);
            p.Property(x => x.Amount).HasPrecision(12, 2);
            p.Property(x => x.Currency).HasMaxLength(3);
            p.Property(x => x.PaymentReference).HasMaxLength(100);
            p.HasIndex(x => x.PaidAt);
        });
    }
}
