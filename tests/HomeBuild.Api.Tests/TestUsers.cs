using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Tests;

/// <summary>C6 Lab 3: the test's user, stated once: <c>[AsBuyer(Tenant = "A")]</c>.</summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public abstract class TestUserAttribute : Attribute
{
    /// <summary>"A" is C2's demo tenant (the fixed data); "B" is a second tenant tests can add data to.</summary>
    public string Tenant { get; set; } = "A";

    /// <summary>The user's Cognito subject; by default a fixed one per role and tenant.</summary>
    public string? Sub { get; set; }

    public abstract string Role { get; }

    public Guid TenantId => Tenant switch
    {
        "A" => HomeBuild.Api.Tenancy.Tenants.Demo,
        "B" => Guid.Parse("0199a4f0-0000-7000-8004-0000000000bb"),
        _ => throw new ArgumentOutOfRangeException(nameof(Tenant), Tenant, "Tenants are A or B."),
    };

    public string Subject => Sub ?? $"0199a4f0-0000-7000-8008-{(Tenant == "A" ? "a" : "b")}{Role.GetHashCode(StringComparison.Ordinal) & 0xFFFFFF:x6}00000"[..36];
}

public sealed class AsBuyerAttribute : TestUserAttribute
{
    public override string Role => "buyer";
}

public sealed class AsStaffAttribute(string role = "admin") : TestUserAttribute
{
    public override string Role => role;
}

/// <summary>
/// C6 Lab 3: signs the request in as the user the current test's attribute names, with the claims C4's access tokens plus
/// the claims transformation produce. A test without the attribute falls through to real JWT validation (Bearer).
/// </summary>
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";

    public static TestUserAttribute? CurrentUser()
    {
        if (TestContext.Current?.Metadata.TestDetails is not { } test)
        {
            return null;
        }

        var method = test.ClassType.GetMethod(test.MethodName);
        return method?.GetCustomAttribute<TestUserAttribute>() ?? test.ClassType.GetCustomAttribute<TestUserAttribute>();
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (CurrentUser() is not { } user)
        {
            return await Context.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
        }

        var identity = new ClaimsIdentity(
        [
            new Claim("sub", user.Subject),
            new Claim("client_id", TestTokens.ClientId),
            new Claim("token_use", "access"),
            new Claim("cognito:groups", user.Role),
            new Claim("tenant_id", user.TenantId.ToString()),
        ], SchemeName, "sub", "cognito:groups");
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}