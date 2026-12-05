namespace HomeBuild.Domain;

/// <summary>A buyer's hold on a unit, which expires after the hold period. An entity, not a record.</summary>
public sealed class Reservation
{
    public Reservation(ReservationId id, UnitId unitId, BuyerId buyerId, Money deposit, DateTimeOffset reservedAt, DateTimeOffset expiresAt)
    {
        if (id == default)
        {
            throw new ArgumentException("A reservation needs an ID.", nameof(id));
        }

        if (unitId == default)
        {
            throw new ArgumentException("A reservation needs a unit.", nameof(unitId));
        }

        if (buyerId == default)
        {
            throw new ArgumentException("A reservation needs a buyer.", nameof(buyerId));
        }

        ArgumentNullException.ThrowIfNull(deposit);
        if (expiresAt <= reservedAt)
        {
            throw new ArgumentException("A reservation must expire after it was made.", nameof(expiresAt));
        }

        Id = id;
        UnitId = unitId;
        BuyerId = buyerId;
        Deposit = deposit;
        ReservedAt = reservedAt;
        ExpiresAt = expiresAt;
        State = new Held(expiresAt);
    }

    // For EF Core (C3 Lab 1): materialises a stored reservation without re-running the rules.
    private Reservation()
    {
        Deposit = null!;
        State = null!;
    }

    public ReservationId Id { get; }

    public UnitId UnitId { get; }

    public BuyerId BuyerId { get; }

    public Money Deposit { get; }

    public DateTimeOffset ReservedAt { get; }

    public DateTimeOffset ExpiresAt { get; }

    public ReservationState State { get; private set; }

    public bool IsExpiredAt(DateTimeOffset now) => now >= ExpiresAt;

    public TransitionResult Expire(DateTimeOffset now) => Apply(State.Expire(now));

    public TransitionResult Confirm(DateTimeOffset depositPaidAt) => Apply(State.Confirm(depositPaidAt));

    public TransitionResult ConfirmLate(DateTimeOffset depositPaidAt) => Apply(State.ConfirmLate(depositPaidAt));

    public TransitionResult Cancel(DateTimeOffset now) => Apply(State.Cancel(now));

    private TransitionResult Apply(TransitionResult result)
    {
        if (result.Value is Transitioned transitioned)
        {
            State = transitioned.To;
        }

        return result;
    }
}
