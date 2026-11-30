using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Tenancy;

/// <summary>C4 Lab 5: which tenant each Cognito user belongs to. Not tenant-scoped itself: it's read to find the tenant.</summary>
internal sealed class TenancyDbContext(DbContextOptions<TenancyDbContext> options) : DbContext(options)
{
    public DbSet<TenantMembership> Memberships => Set<TenantMembership>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("tenancy");
        modelBuilder.Entity<TenantMembership>(m =>
        {
            m.ToTable("tenant_memberships");
            m.HasKey(x => x.Sub);
            m.Property(x => x.Sub).HasMaxLength(128);
            m.Property(x => x.Roles); // text[]; C16 uses it, C4 reads roles from cognito:groups
        });
    }
}

/// <summary>One user, one tenant (C4); the role set is for C16.</summary>
internal sealed class TenantMembership
{
    public required string Sub { get; init; }

    public required Guid TenantId { get; init; }

    public List<string> Roles { get; init; } = [];
}
