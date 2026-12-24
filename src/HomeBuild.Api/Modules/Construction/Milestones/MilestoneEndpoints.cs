using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using HomeBuild.ServiceDefaults;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction.Milestones;

/// <summary>Site managers start and complete milestones on the developments they're assigned to.</summary>
internal static class MilestoneEndpoints
{
    public static IEndpointRouteBuilder MapMilestones(this IEndpointRouteBuilder app)
    {
        app.MapPost("/units/{unitId}/milestones/{milestone}/start", Start)
            .WithName("StartMilestone")
            .WithSummary("Start a milestone (assigned site manager)")
            .RequireAuthorization(Policies.CanWorkOnSite)
            .MapToApiVersion(2);
        app.MapPost("/units/{unitId}/milestones/{milestone}/complete", Complete)
            .WithName("CompleteMilestone")
            .WithSummary("Complete a milestone (assigned site manager)")
            .RequireAuthorization(Policies.CanWorkOnSite)
            .MapToApiVersion(2);
        app.MapPost("/units/{unitId}/milestones/{milestone}/correction", Correct)
            .WithName("CorrectMilestone")
            .WithSummary("Correct a completed milestone's date, with a reason (admin)")
            .RequireAuthorization(Policies.CanCorrectMilestones)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Results<Ok<MilestoneResponse>, NotFound, ForbidHttpResult, Conflict<ProblemDetails>, UnprocessableEntity<ProblemDetails>>> Start(
        UnitId unitId, Milestone milestone, ConstructionDbContext db, TimeProvider clock, IAuthorizationService authorization, HttpContext http,
        CancellationToken cancellationToken)
    {
        if (await db.BuildProgress.SingleOrDefaultAsync(b => b.UnitId == unitId, cancellationToken) is not { } progress)
        {
            return TypedResults.NotFound();
        }

        if (!(await authorization.AuthorizeAsync(http.User, new Site(progress.DevelopmentId), SiteOperations.ChangeMilestone)).Succeeded)
        {
            return TypedResults.Forbid();
        }

        var old = progress[milestone].CompletedAt;
        return await SaveAsync(db, progress, old, progress.Start(milestone), "start", http, clock, cancellationToken);
    }

    static async Task<Results<Ok<MilestoneResponse>, NotFound, ForbidHttpResult, Conflict<ProblemDetails>, UnprocessableEntity<ProblemDetails>>> Complete(
        UnitId unitId, Milestone milestone, CompleteMilestoneRequest request, ConstructionDbContext db, TimeProvider clock,
        IAuthorizationService authorization, HomeBuild.Api.Tenancy.TenantContext tenant, HttpContext http, CancellationToken cancellationToken)
    {
        using var span = ConstructionTelemetry.StartCompleteMilestone(unitId, milestone, tenant.TenantId);
        try
        {
            if (await db.BuildProgress.SingleOrDefaultAsync(b => b.UnitId == unitId, cancellationToken) is not { } progress)
            {
                span?.SetTag(HomeBuildTelemetry.Outcome, "not_found");
                return TypedResults.NotFound();
            }

            // The development comes from the stored aggregate, never from the request.
            if (!(await authorization.AuthorizeAsync(http.User, new Site(progress.DevelopmentId), SiteOperations.ChangeMilestone)).Succeeded)
            {
                span?.SetTag(HomeBuildTelemetry.Outcome, "forbidden");
                return TypedResults.Forbid();
            }

            var old = progress[milestone].CompletedAt;
            var result = progress.Complete(milestone, Actor(http), request.CompletedAt ?? clock.GetUtcNow());
            var response = await SaveAsync(db, progress, old, result, "complete", http, clock, cancellationToken);
            span?.SetTag(HomeBuildTelemetry.Outcome, ConstructionTelemetry.OutcomeOf(result));
            return response;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            span.Fail(e);
            throw;
        }
    }

    static async Task<Results<Ok<MilestoneResponse>, NotFound, ForbidHttpResult, Conflict<ProblemDetails>, UnprocessableEntity<ProblemDetails>>> Correct(
        UnitId unitId, Milestone milestone, CorrectMilestoneRequest request, ConstructionDbContext db, TimeProvider clock, HttpContext http,
        CancellationToken cancellationToken)
    {
        if (await db.BuildProgress.SingleOrDefaultAsync(b => b.UnitId == unitId, cancellationToken) is not { } progress)
        {
            return TypedResults.NotFound();
        }

        var old = progress[milestone].CompletedAt;
        return await SaveAsync(db, progress, old, progress.CorrectCompletion(milestone, request.CompletedAt, request.Reason ?? ""), "correct", http, clock, cancellationToken, request.Reason);
    }

    private static string Actor(HttpContext http) => http.User.FindFirst("sub")?.Value ?? "unknown";

    internal static async Task<Results<Ok<MilestoneResponse>, NotFound, ForbidHttpResult, Conflict<ProblemDetails>, UnprocessableEntity<ProblemDetails>>> SaveAsync(
        ConstructionDbContext db, BuildProgress progress, DateTimeOffset? oldCompletedAt, MilestoneResult result, string action, HttpContext http, TimeProvider clock,
        CancellationToken cancellationToken, string? reason = null)
    {
        if (result is MilestoneChanged changed)
        {
            db.MilestoneAudit.Add(new MilestoneAudit(Guid.CreateVersion7(), progress.UnitId, changed.Milestone.Milestone, action, Actor(http),
                clock.GetUtcNow(), oldCompletedAt, changed.Milestone.CompletedAt, reason));
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.Ok(MilestoneResponse.Of(changed.Milestone));
        }

        return result switch
        {
            MilestoneStateRefused refused => TypedResults.Conflict(Problem(StatusCodes.Status409Conflict, $"{refused.Milestone} is {refused.Status}: {refused.Reason}")),
            OutOfOrder order => TypedResults.UnprocessableEntity(Problem(StatusCodes.Status422UnprocessableEntity, $"{order.Waiting} must finish before {order.Milestone}.")),
            CompletedBeforePrevious early => TypedResults.UnprocessableEntity(Problem(StatusCodes.Status422UnprocessableEntity, $"{early.Milestone} can't complete before {early.PreviousCompletedAt:O}.")),
            CorrectionRefused correction => TypedResults.UnprocessableEntity(Problem(StatusCodes.Status422UnprocessableEntity, correction.Reason)),
            MilestoneChanged => throw new InvalidOperationException("Handled above."),
        };
    }

    private static ProblemDetails Problem(int status, string detail) => new() { Status = status, Title = "Milestone change refused", Detail = detail };
}

/// <summary>Only the completion time; anything else in the body (a developmentId, a completedBy) is ignored.</summary>
internal sealed record CompleteMilestoneRequest(DateTimeOffset? CompletedAt);

/// <summary>The corrected completion time and why. Who completed it is not part of the request and never changes.</summary>
internal sealed record CorrectMilestoneRequest(DateTimeOffset CompletedAt, string? Reason);

internal sealed record MilestoneResponse(string Milestone, string Status, DateOnly PlannedOn, DateTimeOffset? CompletedAt, string? CompletedBy)
{
    public static MilestoneResponse Of(MilestoneProgress m) => new(m.Milestone.ToString(), m.Status.ToString(), m.PlannedOn, m.CompletedAt, m.CompletedBy);
}