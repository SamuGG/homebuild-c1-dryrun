using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HomeBuild.Api.Events;

/// <summary>
/// Writes the events that tracked aggregates recorded to the context's outbox, in <c>SavingChanges</c>, so the rows join
/// that save's transaction: the message exists if and only if the change commits. See docs/architecture/events.md.
/// </summary>
internal sealed class DomainEventOutbox(TimeProvider clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Collect(DbContext? context)
    {
        if (context is not IHasOutbox outbox)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries<IHasDomainEvents>().Where(e => e.Entity.DomainEvents.Count > 0).ToList())
        {
            // The tenant comes from the aggregate's stored row, never the request.
            var tenantId = entry.Metadata.FindProperty(TenantModel.Property) is null ? Guid.Empty : (Guid)entry.Property(TenantModel.Property).CurrentValue!;
            foreach (var completed in entry.Entity.DomainEvents.OfType<MilestoneCompleted>())
            {
                outbox.OutboxMessages.Add(OutboxMessage.Create(MessageTypes.MilestoneCompleted, tenantId,
                    new MilestoneCompletedMessage(tenantId, completed.UnitId.Value, completed.Milestone.ToString(), completed.CompletedAt, completed.Version,
                        completed.DevelopmentId == default ? null : completed.DevelopmentId.Value),
                    clock.GetUtcNow()));
            }

            entry.Entity.ClearDomainEvents();
        }
    }
}