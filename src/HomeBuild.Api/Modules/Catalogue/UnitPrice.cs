using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Catalogue;

/// <summary>One entry in a unit's price history (C3 Lab 4).</summary>
internal sealed class UnitPrice
{
    public UnitPrice(Guid id, UnitId unitId, Money price, DateTimeOffset changedAt)
    {
        Id = id;
        UnitId = unitId;
        Price = price;
        ChangedAt = changedAt;
    }

    private UnitPrice()
    {
        Price = null!;
    }

    public Guid Id { get; }

    public UnitId UnitId { get; }

    public Money Price { get; }

    public DateTimeOffset ChangedAt { get; }
}
