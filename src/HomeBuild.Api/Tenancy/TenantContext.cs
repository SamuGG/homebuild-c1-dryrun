namespace HomeBuild.Api.Tenancy;

/// <summary>The current request's tenant. C3 Lab 7 reads it from <c>X-Tenant-Id</c>; C4 replaces the source with a token claim.</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
}

/// <summary>Scoped: one per request, set once by <see cref="TenantMiddleware"/>.</summary>
internal sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; set; }
}

/// <summary>Fixed tenants: C2's fixed data belongs to the demo tenant.</summary>
public static class Tenants
{
    public static readonly Guid Demo = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");
}
