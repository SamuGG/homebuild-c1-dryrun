namespace HomeBuild.Domain;

public readonly record struct UnitId(Guid Value) : IComparable<UnitId>
{
    // Ordering lets a keyset query say "after this id" (C3 Lab 5); the database orders uuids itself.
    public int CompareTo(UnitId other) => Value.CompareTo(other.Value);
    public static bool operator <(UnitId left, UnitId right) => left.CompareTo(right) < 0;
    public static bool operator >(UnitId left, UnitId right) => left.CompareTo(right) > 0;
    public static bool operator <=(UnitId left, UnitId right) => left.CompareTo(right) <= 0;
    public static bool operator >=(UnitId left, UnitId right) => left.CompareTo(right) >= 0;

    public static UnitId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
    public static bool TryParse(string? text, out UnitId id)
    {
        var ok = Guid.TryParse(text, out var value) && value != Guid.Empty;
        id = ok ? new UnitId(value) : default;
        return ok;
    }
}
