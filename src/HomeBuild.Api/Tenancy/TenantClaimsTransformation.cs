using System.Security.Claims;

using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Tenancy;

/// <summary>
/// C4 Lab 5: adds <c>tenant_id</c> from the user's membership. Authentication can run more than once per request, so the
/// lookup is cached for the request only (this service is scoped); C16 revisits caching across requests.
/// </summary>
internal sealed class TenantClaimsTransformation(TenancyDbContext db) : IClaimsTransformation
{
    public const string TenantClaim = "tenant_id";

    private Guid? _tenant;
    private bool _looked;

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true || principal.HasClaim(c => c.Type == TenantClaim)
            || principal.FindFirstValue("sub") is not { } sub)
        {
            return principal;
        }

        if (!_looked)
        {
            _tenant = await db.Memberships.AsNoTracking().Where(m => m.Sub == sub).Select(m => (Guid?)m.TenantId).SingleOrDefaultAsync();
            _looked = true;
        }

        if (_tenant is { } tenant)
        {
            // A copy: the principal handed in may be shared, and transformations must not change it.
            var copy = principal.Clone();
            ((ClaimsIdentity)copy.Identity!).AddClaim(new Claim(TenantClaim, tenant.ToString()));
            return copy;
        }

        return principal;
    }
}