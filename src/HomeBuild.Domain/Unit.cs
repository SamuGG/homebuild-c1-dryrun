namespace HomeBuild.Domain;

/// <summary>A plot for sale. An entity: a class with an identity, not a record.</summary>
public sealed class Unit
{
    public Unit(UnitId id, DevelopmentId developmentId, int plotNumber, Money price)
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
    }

    public UnitId Id { get; }

    public DevelopmentId DevelopmentId { get; }

    public int PlotNumber { get; }

    public Money Price { get; }

    public UnitStatus Status { get; private set; } = UnitStatus.Available;

    public Reservation Reserve(BuyerId buyerId, Money deposit, Money minimumDeposit, TimeSpan holdPeriod, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(deposit);
        ArgumentNullException.ThrowIfNull(minimumDeposit);
        if (Status != UnitStatus.Available)
        {
            throw new InvalidOperationException($"Plot {PlotNumber} is {Status}, not available.");
        }

        if (deposit.Currency != Price.Currency)
        {
            throw new ArgumentException($"The deposit must be in {Price.Currency}.", nameof(deposit));
        }

        if (deposit.Amount < minimumDeposit.Amount || deposit.Amount > Price.Amount)
        {
            throw new ArgumentOutOfRangeException(nameof(deposit), deposit.Amount, "The deposit must be between the minimum deposit and the price.");
        }

        var reservation = new Reservation(ReservationId.New(), Id, buyerId, deposit, now, now + holdPeriod);
        Status = UnitStatus.Reserved;
        return reservation;
    }
}
