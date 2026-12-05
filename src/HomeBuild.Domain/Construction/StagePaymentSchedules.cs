namespace HomeBuild.Domain.Construction;

/// <summary>One payment due when a milestone completes.</summary>
public sealed record StagePayment(Milestone Milestone, Money Amount);

/// <summary>C7 Lab 3 (Strategy): how a development splits a unit's price into stage payments.</summary>
public interface IStagePaymentSchedule
{
    IReadOnlyList<StagePayment> PaymentsFor(Money price);
}

/// <summary>Percentages at milestones adding up to 100; each stage rounded down to the penny, the last takes the remainder.</summary>
public sealed class PercentageOfPrice : IStagePaymentSchedule
{
    private readonly IReadOnlyList<(Milestone Milestone, decimal Percent)> stages;

    public PercentageOfPrice(IReadOnlyList<(Milestone Milestone, decimal Percent)> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        if (stages.Count == 0 || stages.Sum(s => s.Percent) != 100m || stages.Any(s => s.Percent <= 0))
        {
            throw new ArgumentException("Stage percentages must be positive and add up to 100.", nameof(stages));
        }

        this.stages = [.. stages.OrderBy(s => s.Milestone)];
    }

    public IReadOnlyList<StagePayment> PaymentsFor(Money price)
    {
        ArgumentNullException.ThrowIfNull(price);
        var payments = new List<StagePayment>(stages.Count);
        var paid = 0m;
        foreach (var (milestone, percent) in stages.Take(stages.Count - 1))
        {
            var amount = Math.Floor(price.Amount * percent) / 100m; // price × percent / 100, rounded down to the penny
            payments.Add(new(milestone, new Money(amount, price.Currency)));
            paid += amount;
        }

        payments.Add(new(stages[^1].Milestone, new Money(price.Amount - paid, price.Currency)));
        return payments;
    }
}

/// <summary>Fixed amounts at named milestones; the balance is due at practical completion.</summary>
public sealed class FixedStages : IStagePaymentSchedule
{
    private readonly IReadOnlyList<(Milestone Milestone, Money Amount)> stages;

    public FixedStages(IReadOnlyList<(Milestone Milestone, Money Amount)> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        if (stages.Any(s => s.Milestone == Milestone.PracticalCompletion))
        {
            throw new ArgumentException("Practical completion takes the balance; it can't have a fixed amount.", nameof(stages));
        }

        this.stages = [.. stages.OrderBy(s => s.Milestone)];
    }

    public IReadOnlyList<StagePayment> PaymentsFor(Money price)
    {
        ArgumentNullException.ThrowIfNull(price);
        var fixedTotal = stages.Aggregate(new Money(0m, price.Currency), (sum, s) => sum + s.Amount);
        if (fixedTotal.Amount > price.Amount)
        {
            throw new ArgumentException($"The fixed stages ({fixedTotal.Amount}) exceed the price ({price.Amount}).", nameof(price));
        }

        return [.. stages.Select(s => new StagePayment(s.Milestone, s.Amount)),
            new StagePayment(Milestone.PracticalCompletion, new Money(price.Amount - fixedTotal.Amount, price.Currency))];
    }
}
