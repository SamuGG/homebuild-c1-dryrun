using System.Security.Claims;

using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Modules.Aftercare;

/// <summary>C10 Lab 3: the unit's site manager completes the handover checklist; the buyer reads the handover pack in My Home.</summary>
internal static class HandoverEndpoints
{
    /// <summary>Every item must be done before a home is handed over.</summary>
    public static readonly string[] Checklist = ["Keys", "Meter readings", "Warranty documents"];

    public static IEndpointRouteBuilder MapHandover(this IEndpointRouteBuilder app)
    {
        app.MapPost("/units/{unitId}/handover", Complete)
            .WithName("CompleteHandover").WithTags(AftercareModule.Name)
            .WithSummary("Complete the handover checklist for a confirmed reservation and start the defects period")
            .RequireAuthorization(p => p.RequireRole(Roles.SiteManager))
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .MapToApiVersion(2);
        app.MapGet("/reservations/{reservationId}/handover", ForBuyer)
            .WithName("GetHandoverPack").WithTags(AftercareModule.Name)
            .WithSummary("The buyer's handover pack: checklist, warranties and when the defects period ends")
            .RequireAuthorization(Policies.CanReadOwnProgress)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Results<Created<HandoverPack>, NotFound, Conflict<ProblemDetails>, UnprocessableEntity<ProblemDetails>>> Complete(
        UnitId unitId, CompleteHandover body, ClaimsPrincipal user, ISiteQueries sites, IReservationQueries reservations, ITenantContext tenant,
        AftercareDbContext db, IOptions<AftercareOptions> options, TimeProvider clock, CancellationToken cancellationToken)
    {
        // C4's BOLA: only the site manager of the unit's development; anyone else is told the unit isn't there.
        var sub = user.FindFirstValue("sub") ?? "";
        if (await sites.DevelopmentOfAsync(unitId, cancellationToken) is not { } development || !await sites.ManagesAsync(sub, development, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var missing = Checklist.Except(body.Done ?? [], StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count > 0 || body.Warranties is not { Count: > 0 } warranties || warranties.Any(string.IsNullOrWhiteSpace))
        {
            return TypedResults.UnprocessableEntity(new ProblemDetails
            {
                Title = "The handover checklist isn't complete",
                Detail = missing.Count > 0 ? $"Not done: {string.Join(", ", missing)}." : "Name at least one warranty document.",
            });
        }

        var latest = await reservations.LatestReservationAsync(unitId, cancellationToken);
        var reservation = latest is { State: "Confirmed" } ? await reservations.FindForPaymentAsync(new ReservationId(latest.Id), cancellationToken) : null;
        if (reservation is null)
        {
            return TypedResults.Conflict(new ProblemDetails { Title = "Nothing to hand over", Detail = "Only a home with a confirmed (deposit-paid) reservation can be handed over." });
        }

        if (await db.Handovers.AnyAsync(h => h.UnitId == unitId.Value, cancellationToken))
        {
            return TypedResults.Conflict(new ProblemDetails { Title = "Already handed over", Detail = "This home's handover is complete." });
        }

        var now = clock.GetUtcNow();
        var handover = new Handover
        {
            UnitId = unitId.Value,
            ReservationId = reservation.Id.Value,
            BuyerId = reservation.BuyerId.Value,
            DevelopmentId = development.Value,
            SiteManager = sub,
            HandedOverAt = now,
            DefectsPeriodEndsOn = DateOnly.FromDateTime(now.UtcDateTime).AddMonths(options.Value.DefectsPeriodMonths),
            Checklist = [.. Checklist],
            Warranties = [.. warranties.Select(w => w.Trim())],
        };
        db.Handovers.Add(handover);
        // HandoverCompleted joins the handover's transaction through the outbox (SaveChanges is one transaction).
        var tenantId = tenant.TenantId!.Value;
        db.OutboxMessages.Add(OutboxMessage.Create(MessageTypes.HandoverCompleted, tenantId, new HandoverCompletedMessage(tenantId, handover.UnitId,
            handover.ReservationId, handover.DevelopmentId, now, handover.DefectsPeriodEndsOn), now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return TypedResults.Conflict(new ProblemDetails { Title = "Already handed over", Detail = "This home's handover is complete." });
        }

        return TypedResults.Created($"/v2/reservations/{handover.ReservationId}/handover", HandoverPack.From(handover));
    }

    static async Task<Results<Ok<HandoverPack>, NotFound>> ForBuyer(ReservationId reservationId, ClaimsPrincipal user, IReservationQueries reservations,
        AftercareDbContext db, CancellationToken cancellationToken)
    {
        var r = await reservations.FindForPaymentAsync(reservationId, cancellationToken);
        if (r is null || ReservationOperations.BuyerOf(user) != r.BuyerId)
        {
            return TypedResults.NotFound();
        }

        var handover = await db.Handovers.AsNoTracking().FirstOrDefaultAsync(h => h.ReservationId == reservationId.Value, cancellationToken);
        return handover is null ? TypedResults.NotFound() : TypedResults.Ok(HandoverPack.From(handover));
    }
}

/// <summary>What the site manager sends: the checklist items done, and the warranty documents handed over, by name.</summary>
internal sealed record CompleteHandover(IReadOnlyList<string>? Done, IReadOnlyList<string>? Warranties);

/// <summary>The handover pack in My Home.</summary>
internal sealed record HandoverPack(Guid UnitId, Guid ReservationId, DateTimeOffset HandedOverAt, DateOnly DefectsPeriodEndsOn,
    IReadOnlyList<string> Checklist, IReadOnlyList<string> Warranties)
{
    public static HandoverPack From(Handover h) => new(h.UnitId, h.ReservationId, h.HandedOverAt, h.DefectsPeriodEndsOn, h.Checklist, h.Warranties);
}