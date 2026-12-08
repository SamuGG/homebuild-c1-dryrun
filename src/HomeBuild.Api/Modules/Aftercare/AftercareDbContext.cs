using HomeBuild.Messaging;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Aftercare;

/// <summary>C10 Lab 3: a completed handover: the checklist as done, the warranties by name, and the defects period.</summary>
internal sealed class Handover
{
    public Guid UnitId { get; init; }

    public Guid ReservationId { get; init; }

    public Guid BuyerId { get; init; }

    public Guid DevelopmentId { get; init; }

    public string SiteManager { get; init; } = "";

    public DateTimeOffset HandedOverAt { get; init; }

    public DateOnly DefectsPeriodEndsOn { get; init; }

    public List<string> Checklist { get; init; } = [];

    public List<string> Warranties { get; init; } = [];
}

internal enum SnagSeverity
{
    Minor,
    Major,
    Urgent,
}

/// <summary>C10 Lab 3: a defect a buyer reports in the defects period. Its state is a <see cref="HomeBuild.Domain.Aftercare.SnagState"/>, stored by name.</summary>
internal sealed class Snag
{
    public Guid Id { get; init; }

    public Guid UnitId { get; init; }

    public Guid ReservationId { get; init; }

    public Guid BuyerId { get; init; }

    public Guid DevelopmentId { get; init; }

    public string Area { get; set; } = "";

    public string Description { get; set; } = "";

    public SnagSeverity Severity { get; set; }

    public string State { get; set; } = "";

    public DateOnly? VisitOn { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<SnagEntry> Timeline { get; } = [];
}

internal enum SnagEntryKind
{
    Transition,
    Comment,

    /// <summary>The site manager's own note: never in the buyer's DTO.</summary>
    InternalNote,

    /// <summary>C10 Lab 4: a photo either party uploaded; shown through a short-lived pre-signed GET.</summary>
    Photo,
}

/// <summary>C10 Lab 3: one line of a snag's timeline: a transition, a comment or an internal note, with actor and time.</summary>
internal sealed class SnagEntry
{
    public Guid Id { get; init; }

    public Guid SnagId { get; init; }

    public DateTimeOffset At { get; init; }

    public SnagEntryKind Kind { get; init; }

    public string ActorRole { get; init; } = "";

    public string ActorId { get; init; } = "";

    public string? FromState { get; init; }

    public string? ToState { get; init; }

    public string? Text { get; init; }

    /// <summary>C10 Lab 4: the S3 key, under <c>snags/{tenantId}/{snagId}/</c>. Never sent to clients.</summary>
    public string? PhotoKey { get; init; }
}

/// <summary>C10 Lab 3: Aftercare's tables, in schema <c>aftercare</c>, under row-level security; the outbox is not tenant data.</summary>
internal sealed class AftercareDbContext(DbContextOptions<AftercareDbContext> options) : DbContext(options), IHasOutbox
{
    public const string Schema = "aftercare";

    public DbSet<Handover> Handovers => Set<Handover>();

    public DbSet<Snag> Snags => Set<Snag>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public string OutboxSchema => Schema;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.AddOutbox();
        modelBuilder.Entity<Handover>(h =>
        {
            h.ToTable("handovers");
            h.HasKey(x => x.UnitId); // one handover per home
            h.Property<Guid>("TenantId").HasDefaultValueSql("NULLIF(current_setting('app.tenant_id', true), '')::uuid");
            h.HasIndex("TenantId");
            h.HasIndex(x => x.ReservationId).IsUnique();
            h.Property(x => x.SiteManager).HasMaxLength(64);
            h.Property(x => x.Checklist).HasColumnType("text[]");
            h.Property(x => x.Warranties).HasColumnType("text[]");
        });
        modelBuilder.Entity<Snag>(s =>
        {
            s.ToTable("snags");
            s.HasKey(x => x.Id);
            s.Property(x => x.Id).ValueGeneratedNever();
            s.Property<Guid>("TenantId").HasDefaultValueSql("NULLIF(current_setting('app.tenant_id', true), '')::uuid");
            s.HasIndex("TenantId");
            s.HasIndex(x => x.ReservationId);
            s.HasIndex(x => new { x.DevelopmentId, x.State });
            s.Property(x => x.Area).HasMaxLength(100);
            s.Property(x => x.Description).HasMaxLength(2000);
            s.Property(x => x.Severity).HasConversion<string>().HasMaxLength(16);
            s.Property(x => x.State).HasMaxLength(20);
            s.HasMany(x => x.Timeline).WithOne().HasForeignKey(e => e.SnagId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SnagEntry>(e =>
        {
            e.ToTable("snag_timeline");
            e.HasKey(x => x.Id);
            // The app assigns the ID (Version 7). Without this EF takes a set key on a new timeline line reached through a
            // tracked snag for an existing row and sends UPDATE instead of INSERT (DbUpdateConcurrencyException).
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property<Guid>("TenantId").HasDefaultValueSql("NULLIF(current_setting('app.tenant_id', true), '')::uuid");
            e.HasIndex(x => new { x.SnagId, x.At });
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ActorRole).HasMaxLength(20);
            e.Property(x => x.ActorId).HasMaxLength(64);
            e.Property(x => x.FromState).HasMaxLength(20);
            e.Property(x => x.ToState).HasMaxLength(20);
            e.Property(x => x.Text).HasMaxLength(2000);
            e.Property(x => x.PhotoKey).HasMaxLength(300);
        });
    }
}