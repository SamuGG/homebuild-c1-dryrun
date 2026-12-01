using HomeBuild.Domain;

namespace HomeBuild.Testing;

/// <summary>
/// C6 Lab 1: test data builders. Each produces a valid object by default and changes one thing per call:
/// <c>AUnit().Reserved().InDevelopment(dev).Build()</c>. Use with <c>using static HomeBuild.Testing.TestData;</c>.
/// </summary>
public static class TestData
{
    /// <summary>The clock every builder uses unless a test says otherwise.</summary>
    public static readonly DateTimeOffset Now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    public const string Currency = "GBP";

    public static readonly Money MinimumDeposit = Pounds(500m);

    public static readonly TimeSpan HoldPeriod = TimeSpan.FromDays(7);

    public static Money Pounds(decimal amount) => new(amount, Currency);

    public static UnitBuilder AUnit() => new();

    public static ReservationBuilder AReservation() => new();
}

public sealed class UnitBuilder
{
    private UnitId id = UnitId.New();
    private DevelopmentId development = DevelopmentId.New();
    private int plot = 7;
    private Money price = TestData.Pounds(250_000m);
    private UnitSpecification? specification;
    private bool reserved;

    public UnitBuilder WithId(UnitId value) { id = value; return this; }

    public UnitBuilder InDevelopment(DevelopmentId value) { development = value; return this; }

    public UnitBuilder Plot(int value) { plot = value; return this; }

    public UnitBuilder PricedAt(decimal amount) { price = TestData.Pounds(amount); return this; }

    public UnitBuilder PricedAt(Money value) { price = value; return this; }

    public UnitBuilder WithSpecification(UnitSpecification value) { specification = value; return this; }

    /// <summary>Already reserved by another buyer (through the domain, so the state is real).</summary>
    public UnitBuilder Reserved() { reserved = true; return this; }

    public Unit Build()
    {
        var unit = new Unit(id, development, plot, price, specification);
        if (reserved)
        {
            _ = unit.Reserve(BuyerId.New(), TestData.Pounds(1_000m), TestData.MinimumDeposit, TestData.HoldPeriod, TestData.Now);
        }

        return unit;
    }
}

public sealed class ReservationBuilder
{
    private enum Final { Held, Expired, Confirmed, Cancelled }

    private UnitBuilder unit = TestData.AUnit();
    private UnitId? unitId;
    private BuyerId buyer = BuyerId.New();
    private Money deposit = TestData.Pounds(1_000m);
    private DateTimeOffset reservedAt = TestData.Now;
    private Final state = Final.Held;

    public ReservationBuilder ForUnit(UnitBuilder value) { unit = value; return this; }

    /// <summary>For persistence tests that only have the unit's ID (builds the reservation directly).</summary>
    public ReservationBuilder ForUnitId(UnitId value) { unitId = value; return this; }

    public ReservationBuilder ForBuyer(BuyerId value) { buyer = value; return this; }

    public ReservationBuilder WithDeposit(decimal amount) { deposit = TestData.Pounds(amount); return this; }

    public ReservationBuilder ReservedAt(DateTimeOffset value) { reservedAt = value; return this; }

    public ReservationBuilder Expired() { state = Final.Expired; return this; }

    public ReservationBuilder Confirmed() { state = Final.Confirmed; return this; }

    public ReservationBuilder Cancelled() { state = Final.Cancelled; return this; }

    public Reservation Build() => BuildWithUnit().Reservation;

    /// <summary>The reservation and the unit it reserved (null when built from a unit ID only).</summary>
    public (Reservation Reservation, Unit? Unit) BuildWithUnit()
    {
        Unit? built = null;
        Reservation reservation;
        if (unitId is { } id)
        {
            reservation = new Reservation(ReservationId.New(), id, buyer, deposit, reservedAt, reservedAt + TestData.HoldPeriod);
        }
        else
        {
            built = unit.Build();
            var result = built.Reserve(buyer, deposit, TestData.MinimumDeposit, TestData.HoldPeriod, reservedAt);
            reservation = result.Value is Reserved r ? r.Reservation
                : throw new InvalidOperationException($"The builder's defaults didn't reserve the unit: {result.Value}.");
        }

        if (state == Final.Expired)
        {
            _ = reservation.Expire(reservation.ExpiresAt);
        }
        else if (state == Final.Confirmed)
        {
            _ = reservation.Confirm(reservedAt.AddHours(1));
        }
        else if (state == Final.Cancelled)
        {
            _ = reservation.Cancel(reservedAt.AddHours(1));
        }
        return (reservation, built);
    }
}
