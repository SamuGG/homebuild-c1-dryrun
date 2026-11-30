namespace HomeBuild.Domain;

public readonly record struct DevelopmentId(Guid Value)
{
    public static DevelopmentId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
    public static bool TryParse(string? text, out DevelopmentId id)
    {
        var ok = Guid.TryParse(text, out var value) && value != Guid.Empty;
        id = ok ? new DevelopmentId(value) : default;
        return ok;
    }
}
