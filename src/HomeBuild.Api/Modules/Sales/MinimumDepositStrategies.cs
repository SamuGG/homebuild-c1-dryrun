using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>How a development sets its minimum deposit.</summary>
internal interface IMinimumDepositStrategy
{
    Money MinimumFor(Unit unit, ReservationPolicy policy);
}

/// <summary><c>fixed</c>: the configured minimum (C1 Lab 4's <c>Reservation:MinimumDeposit</c>).</summary>
internal sealed class FixedMinimumDeposit : IMinimumDepositStrategy
{
    public Money MinimumFor(Unit unit, ReservationPolicy policy) => policy.MinimumDeposit;
}

/// <summary><c>percentage</c>: 5% of the unit's price.</summary>
internal sealed class PercentageMinimumDeposit : IMinimumDepositStrategy
{
    public Money MinimumFor(Unit unit, ReservationPolicy policy) => new(unit.Price.Amount * 0.05m, unit.Price.Currency);
}
