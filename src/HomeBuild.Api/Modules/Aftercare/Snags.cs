using System.Security.Claims;

using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Aftercare;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Aftercare;

/// <summary>What a snag operation came to.</summary>
internal abstract record SnagOutcome
{
    public sealed record Done(Snag Snag, SnagActor Actor) : SnagOutcome;

    /// <summary>Not this caller's snag (another buyer, a site manager elsewhere): reported as not found (C4's BOLA).</summary>
    public sealed record NotFound : SnagOutcome;

    /// <summary>The caller may see the snag but not do this (the other party's action, an internal note by a buyer).</summary>
    public sealed record Forbidden(string Reason) : SnagOutcome;

    /// <summary>Not allowed from the snag's state, for anyone; or a required detail is missing.</summary>
    public sealed record Refused(string Reason) : SnagOutcome;

    /// <summary>C10 Lab 4: the request names something that isn't this snag's (a photo key outside its prefix).</summary>
    public sealed record Invalid(string Field, string Reason) : SnagOutcome;
}

/// <summary>
/// C10 Lab 3: creating snags and moving them through <see cref="SnagLifecycle"/>. Each change locks the snag's row, applies
/// the table, writes the timeline line, and (on Report) <c>SnagReported</c> to the outbox, in one transaction.
/// </summary>
internal sealed class Snags(AftercareDbContext db, ISiteQueries sites, ITenantContext tenant, TimeProvider clock, SnagReminderScheduling reminders,
    [FromKeyedServices(AftercareClock.Key)] TimeProvider rulesClock)
{
    /// <summary>Which party the caller is for this snag, or null if neither (then the snag is not found for them).</summary>
    public async Task<SnagActor?> ActorAsync(Snag snag, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var sub = user.FindFirstValue("sub");
        if (user.IsInRole(Roles.Buyer) && Guid.TryParse(sub, out var buyer) && buyer == snag.BuyerId)
        {
            return SnagActor.Buyer;
        }

        if (user.IsInRole(Roles.SiteManager) && sub is not null && await sites.ManagesAsync(sub, new DevelopmentId(snag.DevelopmentId), cancellationToken))
        {
            return SnagActor.SiteManager;
        }

        return null;
    }

    public async Task<SnagOutcome> CreateAsync(Handover handover, ClaimsPrincipal user, NewSnag body, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        // C10 Lab 5: the last day counts, by the London date (not the UTC date: 00:30 BST on the next day is still the last day in UTC).
        if (!AftercareTime.InDefectsPeriod(handover.DefectsPeriodEndsOn, rulesClock.GetUtcNow()))
        {
            return new SnagOutcome.Invalid("defectsPeriod", string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Your defects period ended on {handover.DefectsPeriodEndsOn:d MMMM yyyy}, so new snags can't be reported. Please raise a maintenance request instead."));
        }

        if (string.IsNullOrWhiteSpace(body.Area) || string.IsNullOrWhiteSpace(body.Description) || !Enum.TryParse<SnagSeverity>(body.Severity, true, out var severity))
        {
            return new SnagOutcome.Refused("A snag needs an area, a description and a severity (Minor, Major or Urgent).");
        }

        var snag = new Snag
        {
            Id = Guid.CreateVersion7(),
            UnitId = handover.UnitId,
            ReservationId = handover.ReservationId,
            BuyerId = handover.BuyerId,
            DevelopmentId = handover.DevelopmentId,
            Area = body.Area.Trim(),
            Description = body.Description.Trim(),
            Severity = severity,
            State = new Draft().Name,
            CreatedAt = now,
            UpdatedAt = now,
        };
        snag.Timeline.Add(Entry(snag, now, SnagEntryKind.Transition, SnagActor.Buyer, user, null, snag.State, null));
        db.Snags.Add(snag);
        if (body.Report == true)
        {
            Move(snag, SnagLifecycle.Transitions.Single(t => t.Action == SnagAction.Report), user, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        if (body.Report == true)
        {
            await reminders.AfterAsync(tenant.TenantId!.Value, snag, SnagAction.Report, cancellationToken);
        }

        return new SnagOutcome.Done(snag, SnagActor.Buyer);
    }

    public async Task<SnagOutcome> ActAsync(Guid snagId, SnagAction action, DateOnly? visitOn, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var outcome = await MoveAsync(snagId, action, visitOn, user, cancellationToken);
        if (outcome is SnagOutcome.Done done)
        {
            // After the commit (C9 Lab 5): a schedule never points at a change that rolled back.
            await reminders.AfterAsync(tenant.TenantId!.Value, done.Snag, action, cancellationToken);
        }

        return outcome;
    }

    private async Task<SnagOutcome> MoveAsync(Guid snagId, SnagAction action, DateOnly? visitOn, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        await LockedAsync(snagId, user, async (snag, actor) =>
        {
            switch (SnagLifecycle.Apply(SnagState.Parse(snag.State), action, actor))
            {
                case SnagActionNotAllowed refused:
                    return new SnagOutcome.Refused(refused.Reason);
                case SnagWrongActor wrong:
                    return new SnagOutcome.Forbidden(wrong.Reason);
                case SnagMoved moved:
                    if (action == SnagAction.Schedule)
                    {
                        if (visitOn is not { } date || date < AftercareTime.LondonDate(clock.GetUtcNow()))
                        {
                            return new SnagOutcome.Refused("Scheduling needs a visit date that isn't in the past.");
                        }

                        snag.VisitOn = date;
                    }

                    Move(snag, moved.Transition, user, clock.GetUtcNow());
                    return new SnagOutcome.Done(snag, actor);
            }

            throw new InvalidOperationException("Unreachable: the union is exhaustive.");
        }, cancellationToken);

    public async Task<SnagOutcome> CommentAsync(Guid snagId, string text, bool internalNote, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        await LockedAsync(snagId, user, (snag, actor) =>
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Task.FromResult<SnagOutcome>(new SnagOutcome.Refused("A comment needs some text."));
            }

            if (internalNote && actor != SnagActor.SiteManager)
            {
                return Task.FromResult<SnagOutcome>(new SnagOutcome.Forbidden("Only the site manager keeps internal notes."));
            }

            var now = clock.GetUtcNow();
            snag.Timeline.Add(Entry(snag, now, internalNote ? SnagEntryKind.InternalNote : SnagEntryKind.Comment, actor, user, null, null, text.Trim()));
            snag.UpdatedAt = now;
            return Task.FromResult<SnagOutcome>(new SnagOutcome.Done(snag, actor));
        }, cancellationToken);

    /// <summary>C10 Lab 4: a photo the caller uploaded with the POST we signed for this snag, added to the timeline.</summary>
    public async Task<SnagOutcome> AddPhotoAsync(Guid snagId, string key, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        await LockedAsync(snagId, user, (snag, actor) =>
        {
            // Only a key we could have signed for this snag: snags/{tenant}/{snag}/{guid}.jpg|png, nothing else (no other snag,
            // tenant or prefix, no "..", no folders).
            if (!IsPhotoKeyOf(tenant.TenantId!.Value, snag.Id, key))
            {
                return Task.FromResult<SnagOutcome>(new SnagOutcome.Invalid("key", "That photo isn't one uploaded for this snag."));
            }

            var now = clock.GetUtcNow();
            snag.Timeline.Add(Entry(snag, now, SnagEntryKind.Photo, actor, user, null, null, null, key));
            snag.UpdatedAt = now;
            return Task.FromResult<SnagOutcome>(new SnagOutcome.Done(snag, actor));
        }, cancellationToken);

    public static string PhotoPrefix(Guid tenantId, Guid snagId) => $"snags/{tenantId}/{snagId}/";

    public static bool IsPhotoKeyOf(Guid tenantId, Guid snagId, string key)
    {
        var prefix = PhotoPrefix(tenantId, snagId);
        if (!key.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var name = key[prefix.Length..];
        var dot = name.LastIndexOf('.');
        return dot == 36 && Guid.TryParseExact(name[..dot], "D", out _) && name[dot..] is ".jpg" or ".png";
    }

    private async Task<SnagOutcome> LockedAsync(Guid snagId, ClaimsPrincipal user, Func<Snag, SnagActor, Task<SnagOutcome>> change, CancellationToken cancellationToken) =>
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var snag = await db.Snags.FromSql($"SELECT * FROM aftercare.snags WHERE id = {snagId} FOR UPDATE").FirstOrDefaultAsync(ct);
            if (snag is null || await ActorAsync(snag, user, ct) is not { } actor)
            {
                return new SnagOutcome.NotFound();
            }

            await db.Entry(snag).Collection(s => s.Timeline).LoadAsync(ct);
            var outcome = await change(snag, actor);
            if (outcome is SnagOutcome.Done)
            {
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }

            return outcome;
        }, cancellationToken);

    private void Move(Snag snag, SnagTransition transition, ClaimsPrincipal user, DateTimeOffset now)
    {
        snag.Timeline.Add(Entry(snag, now, SnagEntryKind.Transition, transition.Actor, user, snag.State, transition.To.Name,
            transition.Action == SnagAction.Schedule ? $"Visit on {snag.VisitOn:yyyy-MM-dd}" : null));
        snag.State = transition.To.Name;
        snag.UpdatedAt = now;
        if (transition.Action == SnagAction.Report)
        {
            var tenantId = tenant.TenantId!.Value;
            db.OutboxMessages.Add(OutboxMessage.Create(MessageTypes.SnagReported, tenantId, new SnagReportedMessage(tenantId, snag.Id, snag.UnitId,
                snag.DevelopmentId, snag.Area, snag.Severity.ToString(), now), now));
        }
    }

    private static SnagEntry Entry(Snag snag, DateTimeOffset at, SnagEntryKind kind, SnagActor actor, ClaimsPrincipal user, string? from, string? to, string? text,
        string? photoKey = null) => new()
        {
            Id = Guid.CreateVersion7(),
            SnagId = snag.Id,
            At = at,
            Kind = kind,
            ActorRole = actor == SnagActor.Buyer ? Roles.Buyer : Roles.SiteManager,
            ActorId = user.FindFirstValue("sub") ?? "",
            FromState = from,
            ToState = to,
            Text = text,
            PhotoKey = photoKey,
        };
}