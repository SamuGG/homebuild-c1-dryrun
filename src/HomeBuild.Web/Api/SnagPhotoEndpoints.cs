using System.Net;
using System.Net.Http.Json;

using HomeBuild.Web.Auth;

using Microsoft.AspNetCore.Antiforgery;

namespace HomeBuild.Web.Api;

/// <summary>
/// C10 Lab 4: the browser's JSON calls for a snag photo go to the web app (same origin, cookie session, antiforgery header),
/// which calls the API with the user's token; the file goes straight to S3. Images are shown through a redirect to the
/// API's short-lived pre-signed GET, so the page never holds a URL longer than it needs.
/// </summary>
public static class SnagPhotoEndpoints
{
    public static IEndpointRouteBuilder MapSnagPhotoEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/snags/{snagId:guid}/photos").RequireAuthorization(p => p.RequireRole("buyer", "site-manager"));
        group.MapPost("/presign", async (Guid snagId, PresignBody body, UserApi api, CancellationToken ct) =>
            await Relay(await api.CreateClient().PostAsJsonAsync($"v2/snags/{snagId}/photos/uploads", body, ct), ct))
            .WithMetadata(new RequireAntiforgeryTokenAttribute());
        group.MapPost("/attach", async (Guid snagId, AttachBody body, UserApi api, CancellationToken ct) =>
            await Relay(await api.CreateClient().PostAsJsonAsync($"v2/snags/{snagId}/photos", body, ct), ct))
            .WithMetadata(new RequireAntiforgeryTokenAttribute());
        group.MapGet("/{photoId:guid}", async (Guid snagId, Guid photoId, UserApi api, CancellationToken ct) =>
        {
            using var response = await api.CreateClient().GetAsync($"v2/snags/{snagId}/photos/{photoId}/url", ct);
            return response.StatusCode == HttpStatusCode.OK && await response.Content.ReadFromJsonAsync<PhotoUrl>(ct) is { } photo
                ? Results.Redirect(photo.Url.ToString())
                : Results.StatusCode((int)response.StatusCode);
        });
        return app;
    }

    private static async Task<IResult> Relay(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        using (response)
        {
            return Results.Content(await response.Content.ReadAsStringAsync(cancellationToken), response.Content.Headers.ContentType?.ToString() ?? "application/json", statusCode: (int)response.StatusCode);
        }
    }

    public sealed record PresignBody(string ContentType);

    public sealed record AttachBody(string Key);

    private sealed record PhotoUrl(Uri Url, DateTimeOffset ExpiresAt);
}