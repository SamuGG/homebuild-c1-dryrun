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

/// <summary>C7 Lab 6: mark a due stage payment paid, by charging it through the gateway.</summary>
public sealed record MarkPaid(UnitId UnitId, Milestone Milestone, string IdempotencyKey);

/// <summary>A stage payment as stored: due, and paid once <see cref="PaidAt"/> is set.</summary>
public sealed record StagePayment(StagePaymentDue Due, DateTimeOffset? PaidAt = null, string? PaymentReference = null)
{
    public bool IsPaid => PaidAt is not null;
}

public abstract record MarkPaidResult;

public sealed record StagePaid(UnitId UnitId, Milestone Milestone, Money Amount, string PaymentReference, DateTimeOffset PaidAt) : MarkPaidResult;

public sealed record StageAlreadyPaid(UnitId UnitId, Milestone Milestone) : MarkPaidResult;

public sealed record NoStagePaymentDue(UnitId UnitId, Milestone Milestone) : MarkPaidResult;

public sealed record StagePaymentDeclined(string Reason) : MarkPaidResult;

/// <summary>C7 Lab 6: the port to where stage payments are stored (EF Core in HomeBuild.Payments.Infrastructure).</summary>
public interface IPaymentStore
{
    /// <summary>False when one is already recorded for the unit and milestone.</summary>
    Task<bool> TryRecordDueAsync(StagePaymentDue due, CancellationToken cancellationToken);

    Task<StagePayment?> FindAsync(UnitId unitId, Milestone milestone, CancellationToken cancellationToken);

    Task MarkPaidAsync(UnitId unitId, Milestone milestone, string paymentReference, DateTimeOffset paidAt, CancellationToken cancellationToken);

    /// <summary>Unpaid stage payments that became due before <paramref name="cutoff"/>, oldest first.</summary>
    Task<IReadOnlyList<StagePaymentDue>> UnpaidDueBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}

/// <summary>C7 Lab 6 comparison feature: a stage payment is overdue once it's unpaid for longer than the payment terms.</summary>
public sealed record OverdueStagePayment(UnitId UnitId, Milestone Milestone, Money Amount, DateTimeOffset DueFrom, int DaysOverdue);

public interface IOverdueStagePayments
{
    Task<IReadOnlyList<OverdueStagePayment>> ListAsync(DateTimeOffset asOf, CancellationToken cancellationToken);
}

public interface IStagePayments
{
    Task<RecordStagePaymentDueResult> RecordDueAsync(RecordStagePaymentDue command, CancellationToken cancellationToken);
}

/// <summary>C7 Lab 6: paying stage payments. Needs the gateway, so the host registers it in C8 with the Stripe adapter.</summary>
public interface IStagePaymentPayer
{
    Task<MarkPaidResult> MarkPaidAsync(MarkPaid command, CancellationToken cancellationToken);
}

public static class StagePayments
{
    public static IStagePayments Create(IUnitPricing pricing, IStageSchedules schedules, IPaymentStore store) =>
        new StagePaymentHandler(pricing, schedules, store);

    /// <summary>Payment terms: 28 days from the milestone's completion.</summary>
    public static readonly TimeSpan PaymentTerms = TimeSpan.FromDays(28);

    public static IOverdueStagePayments CreateOverdue(IPaymentStore store) => new OverdueStagePayments(store);

    public static IStagePaymentPayer CreatePayer(IPaymentGateway gateway, IPaymentStore store, TimeProvider clock) =>
        new MarkPaidHandler(gateway, store, clock);
}

internal sealed class StagePaymentHandler(IUnitPricing pricing, IStageSchedules schedules, IPaymentStore store) : IStagePayments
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
        return await store.TryRecordDueAsync(due, cancellationToken)
            ? new StagePaymentRecorded(due)
            : new StagePaymentAlreadyRecorded(command.UnitId, command.Milestone);
    }
}

internal sealed class MarkPaidHandler(IPaymentGateway gateway, IPaymentStore store, TimeProvider clock) : IStagePaymentPayer
{
    public async Task<MarkPaidResult> MarkPaidAsync(MarkPaid command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (await store.FindAsync(command.UnitId, command.Milestone, cancellationToken) is not { } payment)
        {
            return new NoStagePaymentDue(command.UnitId, command.Milestone);
        }

        if (payment.IsPaid)
        {
            return new StageAlreadyPaid(command.UnitId, command.Milestone);
        }

        // The idempotency key makes a retried charge return the first one's result, not charge twice (C8: Stripe).
        var charge = await gateway.ChargeAsync(payment.Due.Amount, command.IdempotencyKey, cancellationToken);
        if (!charge.Succeeded)
        {
            return new StagePaymentDeclined(charge.DeclineReason ?? "Declined");
        }

        var paidAt = clock.GetUtcNow();
        await store.MarkPaidAsync(command.UnitId, command.Milestone, charge.Reference, paidAt, cancellationToken);
        return new StagePaid(command.UnitId, command.Milestone, payment.Due.Amount, charge.Reference, paidAt);
    }
}

internal sealed class OverdueStagePayments(IPaymentStore store) : IOverdueStagePayments
{
    public async Task<IReadOnlyList<OverdueStagePayment>> ListAsync(DateTimeOffset asOf, CancellationToken cancellationToken) =>
        [.. (await store.UnpaidDueBeforeAsync(asOf - StagePayments.PaymentTerms, cancellationToken))
            .Select(d => new OverdueStagePayment(d.UnitId, d.Milestone, d.Amount, d.DueFrom, (int)(asOf - d.DueFrom - StagePayments.PaymentTerms).TotalDays))];
}
