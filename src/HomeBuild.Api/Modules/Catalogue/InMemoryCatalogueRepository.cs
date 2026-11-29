using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>Two developments with three units each, fixed IDs (Lab 5's Bruno collection uses them). C3 replaces this.</summary>
internal sealed class InMemoryCatalogueRepository : ICatalogueRepository
{
    private static readonly DevelopmentId Riverside = new(Guid.Parse("0199a4f0-0000-7000-8000-000000000001"));
    private static readonly DevelopmentId Orchard = new(Guid.Parse("0199a4f0-0000-7000-8000-000000000002"));

    private readonly List<Development> _developments =
    [
        new(Riverside, "Riverside Gardens"),
        new(Orchard, "Orchard Fields"),
    ];

    private readonly List<Unit> _units =
    [
        NewUnit(1, Riverside, 1, 250_000m),
        NewUnit(2, Riverside, 2, 265_000m),
        NewUnit(3, Riverside, 3, 280_000m),
        NewUnit(4, Orchard, 1, 310_000m),
        NewUnit(5, Orchard, 2, 325_000m),
        NewUnit(6, Orchard, 3, 340_000m),
    ];

    private static Unit NewUnit(int n, DevelopmentId development, int plot, decimal price) =>
        new(new UnitId(Guid.Parse($"0199a4f0-0000-7000-8001-{n:D12}")), development, plot, new Money(price, "GBP"));

    public IReadOnlyList<Development> ListDevelopments() => _developments;

    public Development? FindDevelopment(DevelopmentId id) => _developments.Find(d => d.Id == id);

    public IReadOnlyList<Unit> ListUnits(DevelopmentId developmentId) => _units.FindAll(u => u.DevelopmentId == developmentId);

    public Unit? FindUnit(UnitId id) => _units.Find(u => u.Id == id);
}
