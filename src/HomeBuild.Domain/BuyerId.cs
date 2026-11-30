namespace HomeBuild.Domain;

public readonly record struct BuyerId(Guid Value)
{
    public static BuyerId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
    public static bool TryParse(string? text, out BuyerId id)
    {
        var ok = Guid.TryParse(text, out var value) && value != Guid.Empty;
        id = ok ? new BuyerId(value) : default;
        return ok;
    }
}
