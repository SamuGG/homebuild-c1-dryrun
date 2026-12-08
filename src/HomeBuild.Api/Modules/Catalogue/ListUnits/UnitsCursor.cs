using System.Globalization;
using System.Security.Cryptography;

using HomeBuild.Domain;

using Microsoft.AspNetCore.DataProtection;

namespace HomeBuild.Api.Modules.Catalogue.ListUnits;

/// <summary>Opaque, tamper-evident keyset cursor: "price|id" protected with Data Protection (C12 shares the key ring).</summary>
internal sealed class UnitsCursor(IDataProtectionProvider provider)
{
    private readonly IDataProtector protector = provider.CreateProtector("HomeBuild.Catalogue.UnitsCursor.v1");

    public string Write(decimal price, UnitId id) =>
        protector.Protect(string.Create(CultureInfo.InvariantCulture, $"{price}|{id.Value}"));

    public (decimal Price, UnitId Id)? Read(string cursor)
    {
        try
        {
            var parts = protector.Unprotect(cursor).Split('|');
            return parts.Length == 2
                && decimal.TryParse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var price)
                && Guid.TryParse(parts[1], out var id)
                ? (price, new UnitId(id))
                : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}