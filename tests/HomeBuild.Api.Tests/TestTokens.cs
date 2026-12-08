using System.Security.Cryptography;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C4 Lab 3: mints Cognito-shaped tokens (RS256, token_use, client_id, cognito:groups as an array, no aud) with a test key,
/// so tests don't need Cognito. <see cref="ApiFactory"/> points the API's JWT options at this issuer and key.
/// </summary>
public static class TestTokens
{
    public const string Issuer = "https://cognito-idp.eu-west-2.amazonaws.com/eu-west-2_TESTPOOL";
    public const string ClientId = "test-dev-tools-client";
    public const string OtherClientId = "some-other-client";

    /// <summary>C4 Lab 5: fixed subjects, so the fixture can give them memberships.</summary>
    public const string BuyerA = "0199a4f0-0000-7000-8005-0000000000a1";
    public const string OtherBuyer = "0199a4f0-0000-7000-8005-0000000000a2";

    /// <summary>C7 Lab 4: seeded site assignments. A runs Riverside Gardens, B runs Orchard Fields.</summary>
    public const string SiteManagerA = "0199a4f0-0000-7000-8007-0000000000a1";
    public const string SiteManagerB = "0199a4f0-0000-7000-8007-0000000000b1";

    /// <summary>The subject each role's token gets by default; the fixture gives each a demo-tenant membership.</summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultSubs = new Dictionary<string, string>
    {
        ["admin"] = "0199a4f0-0000-7000-8005-000000000001",
        ["sales-agent"] = "0199a4f0-0000-7000-8005-000000000002",
        ["site-manager"] = "0199a4f0-0000-7000-8005-000000000003",
        ["buyer"] = BuyerA,
    };

    public static IEnumerable<string> Members => DefaultSubs.Values.Append(OtherBuyer).Append(SiteManagerA).Append(SiteManagerB);

    public static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "test-key" };

    public static string Access(string role, string? sub = null, string clientId = ClientId, DateTime? expires = null) =>
        Mint(sub ?? DefaultSubs.GetValueOrDefault(role, Guid.NewGuid().ToString()), "access", clientId, [role], expires);

    /// <summary>An ID token: token_use=id and aud instead of client_id, as Cognito issues it.</summary>
    public static string Id(string role, string? sub = null) =>
        Create(new Dictionary<string, object>
        {
            ["sub"] = sub ?? Guid.NewGuid().ToString(),
            ["token_use"] = "id",
            ["aud"] = ClientId,
            ["cognito:groups"] = new[] { role },
            ["email"] = role + "@example.com",
        }, DateTime.UtcNow.AddHours(1));

    public static string Mint(string sub, string tokenUse, string clientId, string[] groups, DateTime? expires = null) =>
        Create(new Dictionary<string, object>
        {
            ["sub"] = sub,
            ["token_use"] = tokenUse,
            ["client_id"] = clientId,
            ["cognito:groups"] = groups,
            ["scope"] = "openid email profile",
        }, expires ?? DateTime.UtcNow.AddHours(1));

    private static string Create(Dictionary<string, object> claims, DateTime expires)
    {
        var notBefore = expires.AddHours(-1) < DateTime.UtcNow ? expires.AddHours(-1) : DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Claims = claims,
            IssuedAt = notBefore,
            NotBefore = notBefore,
            Expires = expires,
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.RsaSha256),
        });
    }

}