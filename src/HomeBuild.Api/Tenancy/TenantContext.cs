namespace HomeBuild.Api.Tenancy;

/// <summary>The current request's tenant, from the token's tenant membership.</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
}

/// <summary>Scoped: one per request, set once by <see cref="TenantMiddleware"/>.</summary>
internal sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; set; }
}

/// <summary>Fixed tenants: the fixed data belongs to the demo tenant.</summary>
public static class Tenants
{
    public static readonly Guid Demo = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");
}