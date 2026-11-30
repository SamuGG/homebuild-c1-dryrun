using HomeBuild.Domain;

/// <summary>Lab 3: one seeded unit held in memory. C2 replaces it with real data.</summary>
internal sealed class UnitStore
{
    private readonly Unit _unit = new(
        new UnitId(Guid.Parse("0199a4f0-0000-7000-8001-000000000001")),
        new DevelopmentId(Guid.Parse("0199a4f0-0000-7000-8000-000000000001")),
        plotNumber: 1,
        new Money(250_000m, "GBP"));

    public Unit? Find(UnitId id) => id == _unit.Id ? _unit : null;
}
