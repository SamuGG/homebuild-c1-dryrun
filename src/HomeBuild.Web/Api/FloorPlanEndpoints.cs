using Microsoft.AspNetCore.Antiforgery;

namespace HomeBuild.Web.Api;

/// <summary>
/// C5 Lab 7: the browser's JSON calls for an upload go to the web app (same origin, cookie session, antiforgery header),
/// which calls the API with the user's token. The file itself goes straight to S3.
/// </summary>
public static class FloorPlanEndpoints
{
    public static IEndpointRouteBuilder MapFloorPlanEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/staff/units/{unitId:guid}/floor-plan")
            .RequireAuthorization(p => p.RequireRole("admin"))
            .WithMetadata(new RequireAntiforgeryTokenAttribute());
        group.MapPost("/presign", async (Guid unitId, FloorPlanClient api, CancellationToken ct) => await Relay(await api.PresignAsync(unitId, ct), ct));
        group.MapPost("/confirm", async (Guid unitId, ConfirmBody body, FloorPlanClient api, CancellationToken ct) => await Relay(await api.ConfirmAsync(unitId, body.Key, ct), ct));
        return app;
    }

    private static async Task<IResult> Relay(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        using (response)
        {
            return Results.Content(await response.Content.ReadAsStringAsync(cancellationToken), response.Content.Headers.ContentType?.ToString() ?? "application/json", statusCode: (int)response.StatusCode);
        }
    }

    public sealed record ConfirmBody(string Key);
}
