using HomeBuild.Api.Events;
using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using HomeBuild.Payments;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HomeBuild.Api.Modules.Payments;

/// <summary>Payments' port to Catalogue, through Catalogue's public queries.</summary>
internal sealed class CatalogueUnitPricing(ICatalogueQueries catalogue) : IUnitPricing
{
    public async Task<UnitPricing?> FindAsync(UnitId unitId, CancellationToken cancellationToken) =>
        await catalogue.FindPriceAndScheduleAsync(unitId, cancellationToken) is { } found ? new UnitPricing(found.Price, found.StageSchedule) : null;
}

/// <summary>The schedules registered as keyed services (C7 Lab 3).</summary>
internal sealed class KeyedStageSchedules(IServiceProvider services) : IStageSchedules
{
    public IStagePaymentSchedule Named(string key) => services.GetRequiredKeyedService<IStagePaymentSchedule>(key);
}

/// <summary>EF Core ledger. The primary key (unit, milestone) makes recording idempotent, even when two handlers race.</summary>
internal sealed class EfStagePaymentLedger(PaymentsDbContext db) : IStagePaymentLedger
{
    public async Task<bool> TryRecordAsync(StagePaymentDue due, CancellationToken cancellationToken)
    {
        if (await db.StagePaymentsDue.AnyAsync(p => p.UnitId == due.UnitId && p.Milestone == due.Milestone, cancellationToken))
        {
            return false;
        }

        var row = new StagePaymentDueRow(due.UnitId, due.Milestone, due.Amount.Amount, due.Amount.Currency, due.DueFrom);
        db.StagePaymentsDue.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(row).State = EntityState.Detached;
            return false;
        }
    }
}

/// <summary>C7 Lab 5: a completed milestone may make a stage payment due.</summary>
internal sealed class RecordStagePaymentOnMilestoneCompleted(IStagePayments payments) : IDomainEventHandler<MilestoneCompleted>
{
    public Task HandleAsync(MilestoneCompleted domainEvent, CancellationToken cancellationToken) =>
        payments.RecordDueAsync(new RecordStagePaymentDue(domainEvent.UnitId, domainEvent.Milestone, domainEvent.CompletedAt), cancellationToken);
}
