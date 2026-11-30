using System.Collections.Concurrent;
using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>Two developments with three units each, fixed IDs (Lab 5's Bruno collection uses them). C3 replaces this.</summary>
// One instance serves every request at once, so its storage is thread-safe (ConcurrentDictionary).
internal sealed class InMemoryCatalogueRepository : ICatalogueRepository
{
    private static readonly DevelopmentId Riverside = new(Guid.Parse("0199a4f0-0000-7000-8000-000000000001"));
    private static readonly DevelopmentId Orchard = new(Guid.Parse("0199a4f0-0000-7000-8000-000000000002"));

    private readonly ConcurrentDictionary<DevelopmentId, Development> _developments = new(
    [
        Entry(new Development(Riverside, "Riverside Gardens", "fixed")),
        Entry(new Development(Orchard, "Orchard Fields", "percentage")),
    ]);

    private readonly ConcurrentDictionary<UnitId, Unit> _units = new(
    [
        Entry(NewUnit(1, Riverside, 1, 250_000m)),
        Entry(NewUnit(2, Riverside, 2, 265_000m)),
        Entry(NewUnit(3, Riverside, 3, 280_000m)),
        Entry(NewUnit(4, Orchard, 1, 310_000m)),
        Entry(NewUnit(5, Orchard, 2, 325_000m)),
        Entry(NewUnit(6, Orchard, 3, 340_000m)),
    ]);

    private static KeyValuePair<DevelopmentId, Development> Entry(Development d) => new(d.Id, d);

    private static KeyValuePair<UnitId, Unit> Entry(Unit u) => new(u.Id, u);

    private static Unit NewUnit(int n, DevelopmentId development, int plot, decimal price) =>
        new(new UnitId(Guid.Parse($"0199a4f0-0000-7000-8001-{n:D12}")), development, plot, new Money(price, "GBP"));

    public IReadOnlyList<Development> ListDevelopments() => [.. _developments.Values.OrderBy(d => d.Id.Value)];

    public Development? FindDevelopment(DevelopmentId id) => _developments.GetValueOrDefault(id);

    public IReadOnlyList<Unit> ListUnits(DevelopmentId developmentId) =>
        [.. _units.Values.Where(u => u.DevelopmentId == developmentId).OrderBy(u => u.PlotNumber)];

    public Unit? FindUnit(UnitId id) => _units.GetValueOrDefault(id);
}
