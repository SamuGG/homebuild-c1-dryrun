using System.Security.Claims;

namespace HomeBuild.Api.Auth;

/// <summary>C4 Lab 3: what the API made of the caller's token.</summary>
internal static class MeEndpoint
{
    public static IEndpointRouteBuilder MapMe(this IEndpointRouteBuilder app)
    {
        app.MapGet("/me", (ClaimsPrincipal user) => TypedResults.Ok(new MeResponse(
                user.FindFirstValue("sub"),
                user.FindFirstValue("client_id"),
                [.. user.FindAll(AuthSetup.RoleClaim).Select(c => c.Value)])))
            .WithName("Me")
            .WithSummary("The signed-in caller: subject, client and roles")
            .WithTags("Identity")
            .RequireAuthorization();
        return app;
    }
}

internal sealed record MeResponse(string? Subject, string? ClientId, IReadOnlyList<string> Roles);
