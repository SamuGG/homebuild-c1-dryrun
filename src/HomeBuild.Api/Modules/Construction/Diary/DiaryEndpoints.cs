using System.ComponentModel.DataAnnotations;

using HomeBuild.Api.Storage;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction.Diary;

/// <summary>C7 Lab 4: the site diary. Assigned site managers write it; they and admins read it.</summary>
internal static class DiaryEndpoints
{
    public const string PhotoContentType = "image/jpeg";
    public const long MaxPhotoBytes = 8 * 1024 * 1024;

    public static string PhotoPrefix(Guid tenant, Guid unit) => $"diary/{tenant}/{unit}/";

    public static IEndpointRouteBuilder MapDiary(this IEndpointRouteBuilder app)
    {
        app.MapPost("/units/{unitId}/diary", Write)
            .WithName("WriteDiaryEntry")
            .WithSummary("Write a site diary entry (assigned site manager)")
            .ProducesValidationProblem()
            .RequireAuthorization(Policies.CanWorkOnSite)
            .MapToApiVersion(2);
        app.MapGet("/units/{unitId}/diary", Read)
            .WithName("ReadDiary")
            .WithSummary("A unit's site diary (assigned site manager or admin)")
            .RequireAuthorization(Policies.CanWorkOnSite)
            .MapToApiVersion(2);
        app.MapPost("/units/{unitId}/diary/photos", PresignPhoto)
            .WithName("PresignDiaryPhoto")
            .WithSummary("A pre-signed POST for one diary photo, straight to diary/{tenant}/{unit}/{guid}.jpg")
            .RequireAuthorization(Policies.CanWorkOnSite)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Results<Created<DiaryEntryResponse>, NotFound, ForbidHttpResult, ValidationProblem>> Write(
        UnitId unitId, WriteDiaryRequest request, ConstructionDbContext db, IAuthorizationService authorization, ITenantContext tenant,
        TimeProvider clock, HttpContext http, CancellationToken cancellationToken)
    {
        if (await SiteOfAsync(db, unitId, cancellationToken) is not { } site)
        {
            return TypedResults.NotFound();
        }

        if (!await AllowedAsync(authorization, http, site, SiteOperations.WriteDiary))
        {
            return TypedResults.Forbid();
        }

        // Photos must be this unit's, uploaded with a POST we signed: anything else is someone else's object.
        var prefix = PhotoPrefix(tenant.TenantId!.Value, unitId.Value);
        var photos = request.PhotoKeys ?? [];
        if (photos.FirstOrDefault(k => !k.StartsWith(prefix, StringComparison.Ordinal) || !k.EndsWith(".jpg", StringComparison.Ordinal)) is { } stray)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["photoKeys"] = [$"'{stray}' is not a photo of this unit."] });
        }

        var entry = new DiaryEntry(Guid.CreateVersion7(), unitId, request.Date, request.Text, request.Weather, [.. photos],
            http.User.FindFirst("sub")?.Value ?? "unknown", clock.GetUtcNow());
        db.DiaryEntries.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/v2/units/{unitId}/diary", DiaryEntryResponse.Of(entry));
    }

    static async Task<Results<Ok<IReadOnlyList<DiaryEntryResponse>>, NotFound, ForbidHttpResult>> Read(
        UnitId unitId, ConstructionDbContext db, IAuthorizationService authorization, HttpContext http, CancellationToken cancellationToken)
    {
        if (await SiteOfAsync(db, unitId, cancellationToken) is not { } site)
        {
            return TypedResults.NotFound();
        }

        if (!await AllowedAsync(authorization, http, site, SiteOperations.ReadDiary))
        {
            return TypedResults.Forbid();
        }

        var entries = await db.DiaryEntries.AsNoTracking().Where(e => e.UnitId == unitId).OrderByDescending(e => e.Date).ThenByDescending(e => e.WrittenAt)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok<IReadOnlyList<DiaryEntryResponse>>([.. entries.Select(DiaryEntryResponse.Of)]);
    }

    static async Task<Results<Ok<PhotoUpload>, NotFound, ForbidHttpResult, ProblemHttpResult>> PresignPhoto(
        UnitId unitId, ConstructionDbContext db, IAuthorizationService authorization, UploadSigner signer, ITenantContext tenant, HttpContext http,
        CancellationToken cancellationToken)
    {
        if (await SiteOfAsync(db, unitId, cancellationToken) is not { } site)
        {
            return TypedResults.NotFound();
        }

        if (!await AllowedAsync(authorization, http, site, SiteOperations.WriteDiary))
        {
            return TypedResults.Forbid();
        }

        if (!signer.IsConfigured)
        {
            return TypedResults.Problem("Photo storage is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        // No check-and-move step: the POST policy already limits the type and size, so the photo lands in its final place.
        var key = $"{PhotoPrefix(tenant.TenantId!.Value, unitId.Value)}{Guid.NewGuid()}.jpg";
        var post = await signer.PresignPostAsync(key, PhotoContentType, MaxPhotoBytes, TimeSpan.FromMinutes(5), cancellationToken);
        return TypedResults.Ok(new PhotoUpload(post.Url, post.Fields, key, MaxPhotoBytes));
    }

    private static async Task<Site?> SiteOfAsync(ConstructionDbContext db, UnitId unitId, CancellationToken cancellationToken) =>
        await db.BuildProgress.AsNoTracking().Where(b => b.UnitId == unitId).Select(b => new Site(b.DevelopmentId)).SingleOrDefaultAsync(cancellationToken);

    private static async Task<bool> AllowedAsync(IAuthorizationService authorization, HttpContext http, Site site, OperationAuthorizationRequirement operation) =>
        (await authorization.AuthorizeAsync(http.User, site, operation)).Succeeded;
}

internal sealed record WriteDiaryRequest(
    DateOnly Date,
    [Required, StringLength(4000, MinimumLength = 1)] string Text,
    [Required, StringLength(100, MinimumLength = 1)] string Weather,
    [MaxLength(10)] IReadOnlyList<string>? PhotoKeys);

internal sealed record DiaryEntryResponse(Guid Id, DateOnly Date, string Text, string Weather, IReadOnlyList<string> PhotoKeys, string WrittenBy, DateTimeOffset WrittenAt)
{
    public static DiaryEntryResponse Of(DiaryEntry e) => new(e.Id, e.Date, e.Text, e.Weather, e.PhotoKeys, e.WrittenBy, e.WrittenAt);
}

internal sealed record PhotoUpload(string Url, IReadOnlyDictionary<string, string> Fields, string Key, long MaxBytes);