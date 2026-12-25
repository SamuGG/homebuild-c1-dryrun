using HomeBuild.Web.Api;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Web.Tests;

/// <summary>A catalogue that needs no API; the counts can be held open to test streaming.</summary>
public sealed class FakeCatalogue : ICatalogueClient
{
    public static readonly Guid Riverside = Guid.Parse("0199a4f0-0000-7000-8000-000000000001");
    public static readonly Guid Plot1 = Guid.Parse("0199a4f0-0000-7000-8001-000000000001");

    public TaskCompletionSource CountsGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool HoldCounts { get; init; }

    public Task<IReadOnlyList<DevelopmentSummary>> ListDevelopmentsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DevelopmentSummary>>([new(Riverside, "Riverside Gardens")]);

    public Task<DevelopmentSummary?> GetDevelopmentAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(id == Riverside ? new DevelopmentSummary(Riverside, "Riverside Gardens") : null);

    public Task<IReadOnlyList<UnitSummary>> ListUnitsAsync(Guid developmentId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UnitSummary>>([new(Plot1, 1, 250_000m, "GBP", "Available")]);

    public async Task<IReadOnlyDictionary<Guid, int>> CountAvailableUnitsAsync(CancellationToken cancellationToken)
    {
        if (HoldCounts)
        {
            await CountsGate.Task.WaitAsync(cancellationToken);
        }

        return new Dictionary<Guid, int> { [Riverside] = 1 };
    }

    public Task<UnitDetail?> GetUnitAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(id == Plot1 ? new UnitDetail(Plot1, Riverside, 1, 250_000m, "GBP", "Available") : null);
}

/// <summary>The web app over a fake catalogue (and fake Sales and a test sign-in).</summary>
public sealed class WebFactory(FakeCatalogue catalogue, IReservationsClient? reservations = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<ICatalogueClient>(catalogue);
            if (reservations is not null)
            {
                s.AddSingleton(reservations);
            }

            // Requests with X-Test-Role are signed in as that role; others fall through to the cookie.
            s.AddAuthentication().AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, TestSignIn>(TestSignIn.SchemeName, null);
            s.PostConfigure<Microsoft.AspNetCore.Authentication.AuthenticationOptions>(o => o.DefaultAuthenticateScheme = TestSignIn.SchemeName);
        });
}

public sealed class TestSignIn(
    Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions> options,
    Microsoft.Extensions.Logging.ILoggerFactory logger, System.Text.Encodings.Web.UrlEncoder encoder)
    : Microsoft.AspNetCore.Authentication.AuthenticationHandler<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";

    protected override async Task<Microsoft.AspNetCore.Authentication.AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers["X-Test-Role"].FirstOrDefault() is not { } role)
        {
            return await Context.AuthenticateAsync(Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme);
        }

        var identity = new System.Security.Claims.ClaimsIdentity(
            [new("email", role + "@example.com"), new("cognito:groups", role)], SchemeName, "email", "cognito:groups");
        // As SaveTokens would: the tokens travel in the ticket's properties.
        var properties = new Microsoft.AspNetCore.Authentication.AuthenticationProperties();
        properties.StoreTokens([new() { Name = "access_token", Value = "test-access" }]);
        return Microsoft.AspNetCore.Authentication.AuthenticateResult.Success(
            new Microsoft.AspNetCore.Authentication.AuthenticationTicket(new System.Security.Claims.ClaimsPrincipal(identity), properties, SchemeName));
    }
}