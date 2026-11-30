namespace HomeBuild.Api.Tenancy;

/// <summary>Reads <c>X-Tenant-Id</c> into the scoped <see cref="TenantContext"/>; a versioned API request without a valid one gets 400.</summary>
internal sealed class TenantMiddleware(RequestDelegate next)
{
    public const string Header = "X-Tenant-Id";

    public async Task InvokeAsync(HttpContext context, TenantContext tenant)
    {
        // Only the versioned API (/v1/..., /v2/...) is tenant-owned; OpenAPI and Scalar are not.
        var path = context.Request.Path.Value ?? "";
        var isApi = path.Length > 2 && path[0] == '/' && path[1] == 'v' && char.IsAsciiDigit(path[2]);
        if (isApi)
        {
            if (!Guid.TryParse(context.Request.Headers[Header], out var id) || id == Guid.Empty)
            {
                await Results.Problem($"The {Header} header is required and must be a GUID.", statusCode: StatusCodes.Status400BadRequest).ExecuteAsync(context);
                return;
            }

            tenant.TenantId = id;
        }

        await next(context);
    }
}
