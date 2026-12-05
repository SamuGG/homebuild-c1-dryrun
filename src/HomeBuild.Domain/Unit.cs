namespace HomeBuild.Domain;

/// <summary>A plot for sale. An entity: a class with an identity, not a record.</summary>
public sealed class Unit
{
    public Unit(UnitId id, DevelopmentId developmentId, int plotNumber, Money price, UnitSpecification? specification = null)
    {
        if (id == default)
        {
            throw new ArgumentException("A unit needs an ID.", nameof(id));
        }

        if (developmentId == default)
        {
            throw new ArgumentException("A unit needs a development.", nameof(developmentId));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(plotNumber);
        ArgumentNullException.ThrowIfNull(price);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(price.Amount, nameof(price));

        Id = id;
        DevelopmentId = developmentId;
        PlotNumber = plotNumber;
        Price = price;
        Specification = specification;
    }

    // For EF Core (C3 Lab 1): materialises a stored unit without re-running the rules.
    private Unit()
    {
        Price = null!;
    }

    public UnitId Id { get; }

    public DevelopmentId DevelopmentId { get; }

    public int PlotNumber { get; }

    public Money Price { get; }

    public UnitStatus Status { get; private set; } = UnitStatus.Available;

    public UnitSpecification? Specification { get; }

    /// <summary>From Reserved back to Available. Releasing a unit that isn't reserved is a programming error.</summary>
    public void Release()
    {
        if (Status != UnitStatus.Reserved)
        {
            throw new InvalidOperationException($"Plot {PlotNumber} is {Status}, not reserved.");
        }

        Status = UnitStatus.Available;
    }

    /// <summary>
    /// C8 Lab 5: takes the unit back for a reservation whose hold ran out but whose deposit then arrived. False if the unit
    /// is no longer available (another buyer holds it, or it was sold): the late deposit is refunded instead.
    /// </summary>
    public bool Rehold()
    {
        if (Status != UnitStatus.Available)
        {
            return false;
        }

        Status = UnitStatus.Reserved;
        return true;
    }

    public ReserveResult Reserve(BuyerId buyerId, Money deposit, ReservationPolicy policy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return Reserve(buyerId, deposit, policy.MinimumDeposit, policy.HoldPeriod, now);
    }

    public ReserveResult Reserve(BuyerId buyerId, Money deposit, Money minimumDeposit, TimeSpan holdPeriod, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(deposit);
        ArgumentNullException.ThrowIfNull(minimumDeposit);
        if (Status != UnitStatus.Available)
        {
            return new UnitUnavailable(Id, Status);
        }

        if (deposit.Currency != Price.Currency)
        {
            throw new ArgumentException($"The deposit must be in {Price.Currency}.", nameof(deposit));
        }

        if (deposit.Amount < minimumDeposit.Amount || deposit.Amount > Price.Amount)
        {
            return new DepositRejected(minimumDeposit, Price, deposit);
        }

        var reservation = new Reservation(ReservationId.New(), Id, buyerId, deposit, now, now + holdPeriod);
        Status = UnitStatus.Reserved;
        return new Reserved(reservation);
    }
}
