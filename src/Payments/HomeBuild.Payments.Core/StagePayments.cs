using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

namespace HomeBuild.Payments;

// C7 Lab 5: stage payments. A completed milestone may make a payment due, by the development's schedule (C7 Lab 3).

/// <summary>Record the stage payment (if any) that a completed milestone makes due.</summary>
public sealed record RecordStagePaymentDue(UnitId UnitId, Milestone Milestone, DateTimeOffset CompletedAt);

/// <summary>A payment the buyer owes from <see cref="DueFrom"/>. One per unit and milestone.</summary>
public sealed record StagePaymentDue(UnitId UnitId, Milestone Milestone, Money Amount, DateTimeOffset DueFrom);

public abstract record RecordStagePaymentDueResult;

public sealed record StagePaymentRecorded(StagePaymentDue Due) : RecordStagePaymentDueResult;

/// <summary>Already recorded for this unit and milestone: running the command twice has one effect.</summary>
public sealed record StagePaymentAlreadyRecorded(UnitId UnitId, Milestone Milestone) : RecordStagePaymentDueResult;

/// <summary>The schedule has no payment at this milestone.</summary>
public sealed record NoStagePaymentAtMilestone(UnitId UnitId, Milestone Milestone) : RecordStagePaymentDueResult;

public sealed record UnitNotPriced(UnitId UnitId) : RecordStagePaymentDueResult;

/// <summary>The port to Catalogue: a unit's price and its development's schedule key.</summary>
public interface IUnitPricing
{
    Task<UnitPricing?> FindAsync(UnitId unitId, CancellationToken cancellationToken);
}

public sealed record UnitPricing(Money Price, string ScheduleKey);

/// <summary>The port to the schedules, by key ("percentage", "fixed").</summary>
public interface IStageSchedules
{
    IStagePaymentSchedule Named(string key);
}

/// <summary>The port to where stage payments are recorded (EF Core in the API's payments schema).</summary>
public interface IStagePaymentLedger
{
    /// <summary>False when one is already recorded for the unit and milestone.</summary>
    Task<bool> TryRecordAsync(StagePaymentDue due, CancellationToken cancellationToken);
}

public interface IStagePayments
{
    Task<RecordStagePaymentDueResult> RecordDueAsync(RecordStagePaymentDue command, CancellationToken cancellationToken);
}

public static class StagePayments
{
    public static IStagePayments Create(IUnitPricing pricing, IStageSchedules schedules, IStagePaymentLedger ledger) =>
        new StagePaymentHandler(pricing, schedules, ledger);
}

internal sealed class StagePaymentHandler(IUnitPricing pricing, IStageSchedules schedules, IStagePaymentLedger ledger) : IStagePayments
{
    public async Task<RecordStagePaymentDueResult> RecordDueAsync(RecordStagePaymentDue command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await pricing.FindAsync(command.UnitId, cancellationToken) is not { } unit)
        {
            return new UnitNotPriced(command.UnitId);
        }

        var payment = schedules.Named(unit.ScheduleKey).PaymentsFor(unit.Price).FirstOrDefault(p => p.Milestone == command.Milestone);
        if (payment is null)
        {
            return new NoStagePaymentAtMilestone(command.UnitId, command.Milestone);
        }

        var due = new StagePaymentDue(command.UnitId, command.Milestone, payment.Amount, command.CompletedAt);
        return await ledger.TryRecordAsync(due, cancellationToken)
            ? new StagePaymentRecorded(due)
            : new StagePaymentAlreadyRecorded(command.UnitId, command.Milestone);
    }
}
