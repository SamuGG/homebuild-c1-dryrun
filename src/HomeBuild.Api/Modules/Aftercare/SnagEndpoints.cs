using System.Security.Claims;

using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;
using HomeBuild.Domain.Aftercare;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Aftercare;

/// <summary>
/// C10 Lab 3: buyers report snags on their handed-over home; the site manager of its development manages them. Each party
/// gets its own DTO: the buyer's never carries internal notes.
/// </summary>
internal static class SnagEndpoints
{
    public static IEndpointRouteBuilder MapSnags(this IEndpointRouteBuilder app)
    {
        var tags = AftercareModule.Name;
        app.MapPost("/reservations/{reservationId}/snags", Create).WithName("ReportSnag").WithTags(tags)
            .WithSummary("Create a snag on the buyer's handed-over home (Draft, or Reported with report=true)")
            .RequireAuthorization(Policies.CanReadOwnProgress).ProducesProblem(StatusCodes.Status409Conflict).MapToApiVersion(2);
        app.MapGet("/reservations/{reservationId}/snags", ForBuyer).WithName("GetMySnags").WithTags(tags)
            .WithSummary("The buyer's snags for this home, with their timelines").RequireAuthorization(Policies.CanReadOwnProgress).MapToApiVersion(2);
        app.MapGet("/developments/{developmentId:guid}/snags", ForSite).WithName("GetSiteSnags").WithTags(tags)
            .WithSummary("The snags on a development, for its site manager").RequireAuthorization(p => p.RequireRole(Roles.SiteManager)).MapToApiVersion(2);
        app.MapGet("/snags/{snagId:guid}", Get).WithName("GetSnag").WithTags(tags)
            .WithSummary("One snag, as the caller's party sees it").RequireAuthorization(p => p.RequireRole(Roles.Buyer, Roles.SiteManager)).MapToApiVersion(2);
        app.MapPost("/snags/{snagId:guid}/{action}", Act).WithName("ActOnSnag").WithTags(tags)
            .WithSummary("Move a snag on: report, acknowledge, schedule (with visitOn), fix, confirm, close or dispute")
            .RequireAuthorization(p => p.RequireRole(Roles.Buyer, Roles.SiteManager))
            .ProducesProblem(StatusCodes.Status403Forbidden).ProducesProblem(StatusCodes.Status409Conflict).MapToApiVersion(2);
        app.MapPost("/snags/{snagId:guid}/comments", Comment).WithName("CommentOnSnag").WithTags(tags)
            .WithSummary("Comment on a snag; the site manager may add an internal note the buyer never sees")
            .RequireAuthorization(p => p.RequireRole(Roles.Buyer, Roles.SiteManager)).MapToApiVersion(2);
        return app;
    }

    static async Task<Handover?> OwnHandoverAsync(ReservationId reservationId, ClaimsPrincipal user, IReservationQueries reservations, AftercareDbContext db,
        CancellationToken cancellationToken)
    {
        var r = await reservations.FindForPaymentAsync(reservationId, cancellationToken);
        return r is null || ReservationOperations.BuyerOf(user) != r.BuyerId
            ? null
            : await db.Handovers.AsNoTracking().FirstOrDefaultAsync(h => h.ReservationId == reservationId.Value, cancellationToken);
    }

    static async Task<Results<Created<BuyerSnag>, NotFound, Conflict<ProblemDetails>, ProblemHttpResult>> Create(ReservationId reservationId, NewSnag body, ClaimsPrincipal user,
        IReservationQueries reservations, AftercareDbContext db, Snags snags, CancellationToken cancellationToken)
    {
        if (await OwnHandoverAsync(reservationId, user, reservations, db, cancellationToken) is not { } handover)
        {
            return TypedResults.NotFound(); // not theirs, or not handed over yet
        }

        return await snags.CreateAsync(handover, user, body, cancellationToken) switch
        {
            SnagOutcome.Done done => TypedResults.Created($"/v2/snags/{done.Snag.Id}", BuyerSnag.From(done.Snag)),
            SnagOutcome.Refused refused => TypedResults.Conflict(new ProblemDetails { Title = "The snag can't be reported", Detail = refused.Reason }),
            SnagOutcome.Invalid invalid => TypedResults.Problem(new HttpValidationProblemDetails(new Dictionary<string, string[]> { [invalid.Field] = [invalid.Reason] })
            {
                Title = "The snag can't be reported",
                Detail = invalid.Reason,
                Status = StatusCodes.Status422UnprocessableEntity,
            }),
            _ => TypedResults.NotFound(),
        };
    }

    static async Task<Results<Ok<List<BuyerSnag>>, NotFound>> ForBuyer(ReservationId reservationId, ClaimsPrincipal user, IReservationQueries reservations,
        AftercareDbContext db, CancellationToken cancellationToken)
    {
        var r = await reservations.FindForPaymentAsync(reservationId, cancellationToken);
        if (r is null || ReservationOperations.BuyerOf(user) != r.BuyerId)
        {
            return TypedResults.NotFound();
        }

        var list = await db.Snags.AsNoTracking().Include(s => s.Timeline).Where(s => s.ReservationId == reservationId.Value)
            .OrderByDescending(s => s.CreatedAt).ToListAsync(cancellationToken);
        return TypedResults.Ok(list.Select(BuyerSnag.From).ToList());
    }

    static async Task<Results<Ok<List<StaffSnag>>, NotFound>> ForSite(Guid developmentId, string? state, ClaimsPrincipal user, ISiteQueries sites,
        AftercareDbContext db, CancellationToken cancellationToken)
    {
        if (!await sites.ManagesAsync(user.FindFirstValue("sub") ?? "", new DevelopmentId(developmentId), cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var query = db.Snags.AsNoTracking().Include(s => s.Timeline).Where(s => s.DevelopmentId == developmentId);
        if (!string.IsNullOrEmpty(state))
        {
            query = query.Where(s => s.State == state);
        }

        var list = await query.OrderBy(s => s.CreatedAt).ToListAsync(cancellationToken);
        return TypedResults.Ok(list.Select(StaffSnag.From).ToList());
    }

    static async Task<Results<Ok<BuyerSnag>, Ok<StaffSnag>, NotFound>> Get(Guid snagId, ClaimsPrincipal user, AftercareDbContext db, Snags snags,
        CancellationToken cancellationToken)
    {
        var snag = await db.Snags.AsNoTracking().Include(s => s.Timeline).FirstOrDefaultAsync(s => s.Id == snagId, cancellationToken);
        return snag is null ? TypedResults.NotFound() : await snags.ActorAsync(snag, user, cancellationToken) switch
        {
            SnagActor.Buyer => TypedResults.Ok(BuyerSnag.From(snag)),
            SnagActor.SiteManager => TypedResults.Ok(StaffSnag.From(snag)),
            _ => TypedResults.NotFound(),
        };
    }

    static async Task<IResult> Act(Guid snagId, string action, SnagActionBody? body, ClaimsPrincipal user, Snags snags, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<SnagAction>(action, true, out var parsed) || int.TryParse(action, out _))
        {
            return TypedResults.NotFound();
        }

        return Respond(await snags.ActAsync(snagId, parsed, body?.VisitOn, user, cancellationToken), "That can't be done to this snag");
    }

    static async Task<IResult> Comment(Guid snagId, CommentBody body, ClaimsPrincipal user, Snags snags, CancellationToken cancellationToken) =>
        Respond(await snags.CommentAsync(snagId, body.Text ?? "", body.Internal == true, user, cancellationToken), "The comment can't be added");

    static IResult Respond(SnagOutcome outcome, string title) => outcome switch
    {
        SnagOutcome.Done { Actor: SnagActor.Buyer } done => TypedResults.Ok(BuyerSnag.From(done.Snag)),
        SnagOutcome.Done done => TypedResults.Ok(StaffSnag.From(done.Snag)),
        SnagOutcome.Forbidden f => TypedResults.Problem(title: title, detail: f.Reason, statusCode: StatusCodes.Status403Forbidden),
        SnagOutcome.Refused r => TypedResults.Problem(title: title, detail: r.Reason, statusCode: StatusCodes.Status409Conflict),
        _ => TypedResults.NotFound(),
    };
}

internal sealed record NewSnag(string? Area, string? Description, string? Severity, bool? Report);

internal sealed record SnagActionBody(DateOnly? VisitOn);

internal sealed record CommentBody(string? Text, bool? Internal);

/// <summary>A timeline line as the buyer sees it.</summary>
internal sealed record TimelineEntry(Guid Id, DateTimeOffset At, string Kind, string Actor, string? From, string? To, string? Text);

/// <summary>The buyer's DTO: no internal notes, by construction (it has nowhere to put them and they're filtered out).</summary>
internal sealed record BuyerSnag(Guid Id, string Area, string Description, string Severity, string State, DateOnly? VisitOn,
    IReadOnlyList<TimelineEntry> Timeline, IReadOnlyList<string> Actions)
{
    public static BuyerSnag From(Snag s) => new(s.Id, s.Area, s.Description, s.Severity.ToString(), s.State, s.VisitOn,
        [.. s.Timeline.Where(e => e.Kind != SnagEntryKind.InternalNote).OrderBy(e => e.At).Select(e => new TimelineEntry(e.Id, e.At, e.Kind.ToString(), e.ActorRole, e.FromState, e.ToState, e.Text))],
        StaffSnag.ActionsFor(s.State, SnagActor.Buyer));
}

/// <summary>The site manager's DTO: the whole timeline, internal notes included, and the home it belongs to.</summary>
internal sealed record StaffSnag(Guid Id, Guid UnitId, Guid ReservationId, string Area, string Description, string Severity, string State,
    DateOnly? VisitOn, IReadOnlyList<TimelineEntry> Timeline, IReadOnlyList<string> Actions)
{
    public static StaffSnag From(Snag s) => new(s.Id, s.UnitId, s.ReservationId, s.Area, s.Description, s.Severity.ToString(), s.State, s.VisitOn,
        [.. s.Timeline.OrderBy(e => e.At).Select(e => new TimelineEntry(e.Id, e.At, e.Kind.ToString(), e.ActorRole, e.FromState, e.ToState, e.Text))],
        ActionsFor(s.State, SnagActor.SiteManager));

    /// <summary>What this party may do next, from the same table the code enforces.</summary>
    public static IReadOnlyList<string> ActionsFor(string state, SnagActor actor) =>
        [.. SnagLifecycle.Transitions.Where(t => t.From.Name == state && t.Actor == actor).Select(t => t.Action.ToString())];
}