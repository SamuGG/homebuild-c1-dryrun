using System.Security.Claims;

namespace HomeBuild.Api.Tenancy;

/// <summary>
/// Sets the scoped <see cref="TenantContext"/>. C4 Lab 5: a signed-in user's tenant comes only from the <c>tenant_id</c>
/// claim (their membership), and <c>X-Tenant-Id</c> is ignored; a signed-in user without a membership gets 403. Anonymous
/// callers (the public catalogue reads) still name the builder with <c>X-Tenant-Id</c>; without it RLS shows them nothing.
/// </summary>
internal sealed class TenantMiddleware(RequestDelegate next)
{
    public const string Header = "X-Tenant-Id";

    public async Task InvokeAsync(HttpContext context, TenantContext tenant)
    {
        // Only the versioned API (/v1/..., /v2/...) is tenant-owned; OpenAPI, Scalar and /me are not.
        var path = context.Request.Path.Value ?? "";
        var isApi = path.Length > 2 && path[0] == '/' && path[1] == 'v' && char.IsAsciiDigit(path[2]);
        if (isApi)
        {
            if (context.User.Identity?.IsAuthenticated == true)
            {
                if (!Guid.TryParse(context.User.FindFirstValue(TenantClaimsTransformation.TenantClaim), out var claimed))
                {
                    await Results.Problem("You have no membership in any tenant.", statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
                    return;
                }

                tenant.TenantId = claimed;
            }
            else if (Guid.TryParse(context.Request.Headers[Header], out var named) && named != Guid.Empty)
            {
                tenant.TenantId = named;
            }
        }

        await next(context);
    }
}
