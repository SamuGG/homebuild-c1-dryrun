namespace HomeBuild.Domain;

public readonly record struct UnitId(Guid Value)
{
    public static UnitId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
    public static bool TryParse(string? text, out UnitId id)
    {
        var ok = Guid.TryParse(text, out var value) && value != Guid.Empty;
        id = ok ? new UnitId(value) : default;
        return ok;
    }
}
