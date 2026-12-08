using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HomeBuild.Api.Modules.Catalogue.FloorPlans;

/// <summary>C5 Lab 7: pre-sign a floor-plan upload, then check the uploaded object and move it to floor-plans/.</summary>
internal static class FloorPlanEndpoints
{
    public static IEndpointRouteBuilder MapFloorPlans(this IEndpointRouteBuilder app)
    {
        app.MapPost("/units/{unitId:guid}/floor-plan/upload", Presign)
            .WithName("PresignFloorPlanUploadV2")
            .WithSummary("A pre-signed POST for one floor-plan PDF (admin)")
            .RequireAuthorization(Policies.CanManageCatalogue)
            .MapToApiVersion(2);
        app.MapPost("/units/{unitId:guid}/floor-plan/confirm", Confirm)
            .WithName("ConfirmFloorPlanUploadV2")
            .WithSummary("Check the uploaded floor plan and move it into place (admin)")
            .RequireAuthorization(Policies.CanManageCatalogue)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Results<Ok<PresignedUpload>, NotFound, ProblemHttpResult>> Presign(
        UnitId unitId, FloorPlanStorage storage, CatalogueDbContext db, ITenantContext tenant, CancellationToken cancellationToken)
    {
        if (!storage.IsConfigured)
        {
            return NotConfigured();
        }

        if (await db.Units.FindAsync([unitId], cancellationToken) is null)
        {
            return TypedResults.NotFound();
        }

        var post = await storage.PresignAsync(tenant.TenantId!.Value, unitId.Value, null, cancellationToken);
        return TypedResults.Ok(new PresignedUpload(post.Url, post.Fields, post.Fields["key"], FloorPlanStorage.MaxBytes));
    }

    static async Task<Results<Ok<ConfirmedUpload>, NotFound, ProblemHttpResult>> Confirm(
        UnitId unitId, ConfirmUploadRequest request, FloorPlanStorage storage, CatalogueDbContext db, ITenantContext tenant, CancellationToken cancellationToken)
    {
        if (!storage.IsConfigured)
        {
            return NotConfigured();
        }

        // Only a key the API issued for this tenant and unit: never trust a key from the browser.
        var prefix = FloorPlanStorage.IncomingPrefix(tenant.TenantId!.Value, unitId.Value);
        if (!request.Key.StartsWith(prefix, StringComparison.Ordinal) || request.Key.Contains("..", StringComparison.Ordinal) || !request.Key.EndsWith(".pdf", StringComparison.Ordinal))
        {
            return TypedResults.Problem("The key wasn't issued for this unit.", statusCode: StatusCodes.Status403Forbidden);
        }

        if (await db.Units.FindAsync([unitId], cancellationToken) is null)
        {
            return TypedResults.NotFound();
        }

        if (await storage.HeadAsync(request.Key, cancellationToken) is not { } head)
        {
            return TypedResults.NotFound();
        }

        if (head.ContentLength > FloorPlanStorage.MaxBytes || head.Headers.ContentType != FloorPlanStorage.ContentType)
        {
            return TypedResults.Problem($"Floor plans are PDFs up to {FloorPlanStorage.MaxBytes / 1024 / 1024} MB.", statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        return TypedResults.Ok(new ConfirmedUpload(await storage.MoveAsync(request.Key, tenant.TenantId.Value, unitId.Value, cancellationToken)));
    }

    private static ProblemHttpResult NotConfigured() =>
        TypedResults.Problem("Floor-plan storage is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
}

internal sealed record PresignedUpload(string Url, IReadOnlyDictionary<string, string> Fields, string Key, long MaxBytes);

internal sealed record ConfirmUploadRequest(string Key);

internal sealed record ConfirmedUpload(string Key);