using System.Data.Common;

using HomeBuild.Api.Messaging;
using HomeBuild.Messaging;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using HomeBuild.Messaging.Contracts;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HomeBuild.Api.Events;

/// <summary>C7 Lab 5: reacts to one kind of domain event, in process, after the publisher's transaction commits.</summary>
internal interface IDomainEventHandler<in TEvent> where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken cancellationToken);
}

/// <summary>
/// C7 Lab 5: collects events from tracked aggregates in <c>SavingChanges</c>, dispatches them in <c>TransactionCommitted</c>,
/// and drops them in <c>SaveChangesFailed</c> and <c>TransactionRolledBack</c>. A save that needs no transaction (one statement,
/// no tenant) has no commit event, so <c>SavedChanges</c> dispatches when no transaction is open. Scoped: one per request.
/// The crash window (commit done, handler not finished) is listed in docs/architecture/events.md; C9's outbox closes it.
/// </summary>
internal sealed partial class DomainEventDispatcher(IServiceProvider services, ILogger<DomainEventDispatcher> logger) : SaveChangesInterceptor, IDbTransactionInterceptor
{
    private readonly Dictionary<DbContext, List<IDomainEvent>> pending = [];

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

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (eventData.Context?.Database.CurrentTransaction is null)
        {
            DispatchAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
        }

        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context?.Database.CurrentTransaction is null)
        {
            await DispatchAsync(eventData.Context, cancellationToken);
        }

        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Drop(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Drop(eventData.Context);
        return Task.CompletedTask;
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) =>
        DispatchAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) =>
        DispatchAsync(eventData.Context, cancellationToken);

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Drop(eventData.Context);

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Drop(eventData.Context);
        return Task.CompletedTask;
    }

    private void Collect(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries<IHasDomainEvents>())
        {
            if (entry.Entity.DomainEvents.Count == 0)
            {
                continue;
            }

            if (!pending.TryGetValue(context, out var list))
            {
                pending[context] = list = [];
            }

            list.AddRange(entry.Entity.DomainEvents);
            WriteToOutbox(context, entry.Metadata.FindProperty(TenantModel.Property) is null ? Guid.Empty : (Guid)entry.Property(TenantModel.Property).CurrentValue!, entry.Entity.DomainEvents);
            entry.Entity.ClearDomainEvents();
        }
    }

    // C9 Lab 2: events that leave the module go to the outbox here, where they are collected, so the rows join this save's
    // transaction: the message exists if and only if the change commits. In-process handlers (Extras, Notifications) still
    // run after commit until their consumers arrive (Lab 6, C10).
    // The tenant comes from the aggregate's stored row, never the request.
    private void WriteToOutbox(DbContext context, Guid tenantId, IEnumerable<IDomainEvent> events)
    {
        if (context is not IHasOutbox outbox)
        {
            return;
        }

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        foreach (var domainEvent in events)
        {
            if (domainEvent is MilestoneCompleted completed)
            {
                outbox.OutboxMessages.Add(OutboxMessage.Create(MessageTypes.MilestoneCompleted, tenantId,
                    new MilestoneCompletedMessage(tenantId, completed.UnitId.Value, completed.Milestone.ToString(), completed.CompletedAt, completed.Version,
                        completed.DevelopmentId == default ? null : completed.DevelopmentId.Value),
                    now));
            }
        }
    }

    private void Drop(DbContext? context)
    {
        if (context is not null)
        {
            pending.Remove(context);
        }
    }

    private async Task DispatchAsync(DbContext? context, CancellationToken cancellationToken)
    {
        if (context is null || !pending.Remove(context, out var events))
        {
            return;
        }

        foreach (var domainEvent in events)
        {
            var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(domainEvent.GetType());
            var handle = handlerType.GetMethod(nameof(IDomainEventHandler<IDomainEvent>.HandleAsync))!;
            foreach (var handler in services.GetServices(handlerType))
            {
                // C7 Lab 5 Break: the change has committed, so a failing handler can't undo it and mustn't stop the others or
                // fail the caller. Log it; the reaction is lost until C9's outbox retries it (docs/architecture/events.md).
                try
                {
                    await (Task)handle.Invoke(handler, [domainEvent, cancellationToken])!;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    HandlerFailed(logger, e is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : e,
                        handler!.GetType().Name, domainEvent.ToString()!);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Domain event handler {Handler} failed for {Event}; the change it reacts to is committed")]
    private static partial void HandlerFailed(ILogger logger, Exception exception, string handler, string @event); // C11 Lab 3: the extended logging generator (via ServiceDefaults) needs a formattable type (LOGGEN036)
}