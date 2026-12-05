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

    internal DbSet<DepositRow> Deposits => Set<DepositRow>();

    internal DbSet<ProcessedWebhookEventRow> ProcessedWebhookEvents => Set<ProcessedWebhookEventRow>();

    internal DbSet<RefundRow> Refunds => Set<RefundRow>();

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
        // C8 Lab 2: deposits are tenant data (RLS); processed event IDs are not (a foreign event has no tenant).
        modelBuilder.Entity<DepositRow>(d =>
        {
            d.ToTable("deposits");
            d.HasKey(x => x.SessionId);
            d.Property(x => x.SessionId).HasMaxLength(255);
            d.Property<Guid>("TenantId").HasDefaultValueSql("NULLIF(current_setting('app.tenant_id', true), '')::uuid");
            d.HasIndex("TenantId");
            d.HasIndex(x => x.ReservationId);
            d.Property(x => x.Currency).HasMaxLength(3);
            d.Property(x => x.Status).HasMaxLength(16);
            d.Property(x => x.PaymentIntentId).HasMaxLength(255);
        });
        modelBuilder.Entity<RefundRow>(r =>
        {
            r.ToTable("refunds");
            r.HasKey(x => x.SessionId);
            r.Property(x => x.SessionId).HasMaxLength(255);
            r.Property<Guid>("TenantId").HasDefaultValueSql("NULLIF(current_setting('app.tenant_id', true), '')::uuid");
            r.HasIndex("TenantId");
            r.HasIndex(x => x.ReservationId);
            r.Property(x => x.PaymentIntentId).HasMaxLength(255);
            r.Property(x => x.Currency).HasMaxLength(3);
            r.Property(x => x.Reason).HasMaxLength(32);
            r.Property(x => x.Status).HasMaxLength(16);
            r.Property(x => x.StripeRefundId).HasMaxLength(255);
        });
        modelBuilder.Entity<ProcessedWebhookEventRow>(e =>
        {
            e.ToTable("processed_webhook_events");
            e.HasKey(x => x.EventId);
            e.Property(x => x.EventId).HasMaxLength(255);
            e.Property(x => x.Type).HasMaxLength(100);
        });
    }
}
