using System.Security.Claims;

using HomeBuild.Api.Storage;
using HomeBuild.Api.Tenancy;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Modules.Aftercare;

/// <summary>
/// C10 Lab 4: snag photos. Either party gets a pre-signed POST for one photo under the snag's prefix, then hands the key back;
/// photos are read through pre-signed GETs issued only to someone who may see the snag. The bucket stays private.
/// </summary>
internal static class SnagPhotoEndpoints
{
    public const long MaxPhotoBytes = 5 * 1024 * 1024;
    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ["image/jpeg"] = ".jpg", ["image/png"] = ".png" };

    public static IEndpointRouteBuilder MapSnagPhotos(this IEndpointRouteBuilder app)
    {
        var tags = AftercareModule.Name;
        app.MapPost("/snags/{snagId:guid}/photos/uploads", Presign).WithName("PresignSnagPhoto").WithTags(tags)
            .WithSummary("A pre-signed POST for one JPEG or PNG (5 MB at most) under snags/{tenant}/{snag}/")
            .RequireAuthorization(p => p.RequireRole(Roles.Buyer, Roles.SiteManager)).MapToApiVersion(2);
        app.MapPost("/snags/{snagId:guid}/photos", Attach).WithName("AddSnagPhoto").WithTags(tags)
            .WithSummary("Add an uploaded photo to the snag's timeline; the key must be the one the upload was signed for")
            .RequireAuthorization(p => p.RequireRole(Roles.Buyer, Roles.SiteManager)).ProducesValidationProblem().MapToApiVersion(2);
        app.MapGet("/snags/{snagId:guid}/photos/{photoId:guid}/url", Url).WithName("GetSnagPhotoUrl").WithTags(tags)
            .WithSummary("A short-lived pre-signed GET for one of the snag's photos")
            .RequireAuthorization(p => p.RequireRole(Roles.Buyer, Roles.SiteManager)).MapToApiVersion(2);
        return app;
    }

    static async Task<IResult> Presign(Guid snagId, PhotoUploadRequest? body, ClaimsPrincipal user, AftercareDbContext db, Snags snags, UploadSigner signer,
        ITenantContext tenant, CancellationToken cancellationToken)
    {
        var snag = await db.Snags.AsNoTracking().FirstOrDefaultAsync(s => s.Id == snagId, cancellationToken);
        if (snag is null || await snags.ActorAsync(snag, user, cancellationToken) is null)
        {
            return TypedResults.NotFound(); // C4's BOLA, before any AWS call
        }

        var contentType = body?.ContentType ?? "image/jpeg";
        if (!Extensions.TryGetValue(contentType, out var extension))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["contentType"] = ["Photos must be JPEG or PNG."] });
        }

        if (!signer.IsConfigured)
        {
            return TypedResults.Problem("Photo storage is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var key = $"{Snags.PhotoPrefix(tenant.TenantId!.Value, snagId)}{Guid.NewGuid()}{extension}";
        var post = await signer.PresignPostAsync(key, contentType, MaxPhotoBytes, TimeSpan.FromMinutes(5), cancellationToken);
        return TypedResults.Ok(new SnagPhotoUpload(post.Url, post.Fields, key, contentType, MaxPhotoBytes));
    }

    static async Task<IResult> Attach(Guid snagId, AttachPhoto body, ClaimsPrincipal user, Snags snags, CancellationToken cancellationToken) =>
        await snags.AddPhotoAsync(snagId, body.Key ?? "", user, cancellationToken) switch
        {
            SnagOutcome.Done { Actor: Domain.Aftercare.SnagActor.Buyer } done => TypedResults.Ok(BuyerSnag.From(done.Snag)),
            SnagOutcome.Done done => TypedResults.Ok(StaffSnag.From(done.Snag)),
            SnagOutcome.Invalid invalid => TypedResults.Problem(new HttpValidationProblemDetails(new Dictionary<string, string[]> { [invalid.Field] = [invalid.Reason] }) { Status = StatusCodes.Status422UnprocessableEntity }),
            _ => TypedResults.NotFound(),
        };

    static async Task<IResult> Url(Guid snagId, Guid photoId, ClaimsPrincipal user, AftercareDbContext db, Snags snags, IObjectUrlSigner signer,
        IOptions<AftercareOptions> options, TimeProvider clock, CancellationToken cancellationToken)
    {
        // The ownership check comes first: only someone who may see the snag gets a URL, and only for its own photos.
        var snag = await db.Snags.AsNoTracking().FirstOrDefaultAsync(s => s.Id == snagId, cancellationToken);
        if (snag is null || await snags.ActorAsync(snag, user, cancellationToken) is null)
        {
            return TypedResults.NotFound();
        }

        var photo = await db.Snags.AsNoTracking().Where(s => s.Id == snagId).SelectMany(s => s.Timeline)
            .FirstOrDefaultAsync(e => e.Id == photoId && e.Kind == SnagEntryKind.Photo, cancellationToken);
        if (photo?.PhotoKey is not { } key)
        {
            return TypedResults.NotFound();
        }

        if (!signer.IsConfigured)
        {
            return TypedResults.Problem("Photo storage is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var lifetime = TimeSpan.FromSeconds(options.Value.PhotoUrlSeconds);
        return TypedResults.Ok(new PhotoUrl(await signer.PresignGetAsync(key, lifetime, cancellationToken), clock.GetUtcNow() + lifetime));
    }
}

internal sealed record PhotoUploadRequest(string? ContentType);

internal sealed record SnagPhotoUpload(string Url, IReadOnlyDictionary<string, string> Fields, string Key, string ContentType, long MaxBytes);

internal sealed record AttachPhoto(string? Key);

internal sealed record PhotoUrl(Uri Url, DateTimeOffset ExpiresAt);