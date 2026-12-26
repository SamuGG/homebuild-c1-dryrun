using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>How a development sets its minimum deposit.</summary>
internal interface IMinimumDepositStrategy
{
    Money MinimumFor(Unit unit, ReservationPolicy policy);
}

/// <summary><c>fixed</c>: the configured minimum.</summary>
internal sealed class FixedMinimumDeposit : IMinimumDepositStrategy
{
    public Money MinimumFor(Unit unit, ReservationPolicy policy) => policy.MinimumDeposit;
}

/// <summary><c>percentage</c>: 5% of the unit's price, rounded up to the penny so that a buyer can pay exactly the minimum.</summary>
internal sealed class PercentageMinimumDeposit : IMinimumDepositStrategy
{
    public Money MinimumFor(Unit unit, ReservationPolicy policy) => new(Math.Ceiling(unit.Price.Amount * 0.05m * 100m) / 100m, unit.Price.Currency);
}