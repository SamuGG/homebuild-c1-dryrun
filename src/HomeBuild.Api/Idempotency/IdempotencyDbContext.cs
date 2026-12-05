using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Idempotency;

/// <summary>C8 Lab 3: one claimed key per caller. Not tenant data: the key is scoped to the caller's <c>sub</c>.</summary>
internal sealed class IdempotencyRecord
{
    public string Caller { get; init; } = "";

    public Guid Key { get; init; }

    public string Fingerprint { get; init; } = "";

    public string Status { get; set; } = InProgress;

    public int? ResponseStatus { get; set; }

    public string? ResponseContentType { get; set; }

    public string? ResponseLocation { get; set; }

    public byte[]? ResponseBody { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public const string InProgress = "in_progress";
    public const string Completed = "completed";
}

/// <summary>C8 Lab 3: the shared idempotency table, in its own schema and context (any module's POST can use it).</summary>
internal sealed class IdempotencyDbContext(DbContextOptions<IdempotencyDbContext> options) : DbContext(options)
{
    public DbSet<IdempotencyRecord> Keys => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("idempotency");
        modelBuilder.Entity<IdempotencyRecord>(k =>
        {
            k.ToTable("idempotency_keys");
            k.HasKey(x => new { x.Caller, x.Key });   // unique on (caller, key): the real guard
            k.Property(x => x.Caller).HasMaxLength(255);
            k.Property(x => x.Fingerprint).HasMaxLength(200);
            k.Property(x => x.Status).HasMaxLength(16);
            k.Property(x => x.ResponseContentType).HasMaxLength(200);
            k.Property(x => x.ResponseLocation).HasMaxLength(500);
            k.HasIndex(x => x.ExpiresAt);
        });
    }
}
