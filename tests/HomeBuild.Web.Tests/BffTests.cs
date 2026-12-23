using System.Net;
using System.Security.Claims;

using HomeBuild.Web.Auth;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace HomeBuild.Web.Tests;

/// <summary>BFF tests that need no Cognito (CI runs these; the Playwright test is opt-in).</summary>
public sealed class BffTests
{
    [Test]
    public async Task Signed_out_user_is_redirected_to_login_for_my_home(CancellationToken cancellationToken)
    {
        await using var web = new WebFactory(new FakeCatalogue());
        using var client = web.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/my-home", cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Redirect);
        await Assert.That(response.Headers.Location!.AbsolutePath).IsEqualTo("/login");
        await Assert.That(response.Headers.Location.Query).Contains("ReturnUrl=%2Fmy-home");
    }

    [Test]
    [Arguments("/units/42?tab=price", "/units/42?tab=price")]
    [Arguments(null, "/")]
    [Arguments("https://evil.example", "/")]
    [Arguments("//evil.example", "/")]
    [Arguments("/\\evil.example", "/")] // browsers read a backslash as a slash
    public async Task Sign_in_returns_only_within_the_site(string? returnUrl, string expected) =>
        await Assert.That(BffSetup.LocalReturnUrl(returnUrl)).IsEqualTo(expected);

    private sealed class TokenEndpoint : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            var form = await request.Content!.ReadAsStringAsync(cancellationToken);
            await Assert.That(form).Contains("grant_type=refresh_token");
            await Assert.That(request.Headers.Authorization?.Scheme).IsEqualTo("Basic"); // confidential client
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"new-access","id_token":"x","expires_in":3600,"token_type":"Bearer"}"""),
            };
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static (CookieValidatePrincipalContext Context, DefaultHttpContext Http) Validating(AuthenticationProperties properties, IServiceProvider services)
    {
        var http = new DefaultHttpContext { RequestServices = services };
        var scheme = new AuthenticationScheme(CookieAuthenticationDefaults.AuthenticationScheme, null, typeof(CookieAuthenticationHandler));
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim("email", "buyer@example.com")], "test")), properties, scheme.Name);
        return (new CookieValidatePrincipalContext(http, scheme, new CookieAuthenticationOptions(), ticket), http);
    }

    [Test]
    public async Task Expired_access_token_is_refreshed_once(CancellationToken cancellationToken)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-11-30T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var oidc = new OpenIdConnectOptions
        {
            ClientId = "web",
            ClientSecret = "test-secret",
            ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration { TokenEndpoint = "https://idp.test/oauth2/token" }),
        };
        var endpoint = new TokenEndpoint();
        await using var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(clock)
            .AddSingleton<IHttpClientFactory>(new Factory(endpoint))
            .AddSingleton<IOptionsMonitor<OpenIdConnectOptions>>(new StaticMonitor(oidc))
            .AddSingleton<TokenRefresher>()
            .AddLogging()
            .BuildServiceProvider();
        // The cookie as SaveTokens wrote it: the access token expires in 30 s, inside the one-minute window.
        var properties = new AuthenticationProperties();
        properties.StoreTokens(
        [
            new() { Name = "access_token", Value = "old-access" },
            new() { Name = "refresh_token", Value = "refresh-1" },
            new() { Name = "expires_at", Value = clock.GetUtcNow().AddSeconds(30).ToString("o", System.Globalization.CultureInfo.InvariantCulture) },
        ]);

        var (first, _) = Validating(properties, services);
        await CookieTokenRefresh.ValidateAsync(first);
        // The next request carries the renewed cookie: its token is fresh, so no second refresh.
        var (second, _) = Validating(first.Properties, services);
        await CookieTokenRefresh.ValidateAsync(second);

        await Assert.That(endpoint.Calls).IsEqualTo(1);
        await Assert.That(first.ShouldRenew).IsTrue();
        await Assert.That(second.ShouldRenew).IsFalse();
        await Assert.That(second.Principal).IsNotNull();
        await Assert.That((first.Properties.GetTokenValue("access_token"), first.Properties.GetTokenValue("refresh_token"))).IsEqualTo(("new-access", "refresh-1"));
        await Assert.That(first.Properties.GetTokenValue("expires_at")).IsEqualTo(clock.GetUtcNow().AddHours(1).ToString("o", System.Globalization.CultureInfo.InvariantCulture));
    }

    private sealed class Rejecting : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":"invalid_grant"}""") });
    }

    private sealed class SignOutRecorder : IAuthenticationService
    {
        public string? SignedOut;

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            SignedOut = scheme;
            return Task.CompletedTask;
        }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => throw new NotSupportedException();
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => throw new NotSupportedException();
    }

    [Test]
    public async Task Failed_refresh_signs_the_user_out(CancellationToken cancellationToken)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-11-30T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var oidc = new OpenIdConnectOptions
        {
            ClientId = "web",
            ClientSecret = "test-secret",
            ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration { TokenEndpoint = "https://idp.test/oauth2/token" }),
        };
        var auth = new SignOutRecorder();
        await using var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(clock)
            .AddSingleton<IHttpClientFactory>(new Factory(new Rejecting()))
            .AddSingleton<IOptionsMonitor<OpenIdConnectOptions>>(new StaticMonitor(oidc))
            .AddSingleton<TokenRefresher>()
            .AddSingleton<IAuthenticationService>(auth)
            .AddLogging()
            .BuildServiceProvider();
        var properties = new AuthenticationProperties();
        properties.StoreTokens(
        [
            new() { Name = "access_token", Value = "old-access" },
            new() { Name = "refresh_token", Value = "revoked" },
            new() { Name = "expires_at", Value = clock.GetUtcNow().AddMinutes(-5).ToString("o", System.Globalization.CultureInfo.InvariantCulture) },
        ]);

        var (context, _) = Validating(properties, services);
        await CookieTokenRefresh.ValidateAsync(context);

        await Assert.That(context.Principal).IsNull();
        await Assert.That(auth.SignedOut).IsEqualTo(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    private sealed class StaticMonitor(OpenIdConnectOptions options) : IOptionsMonitor<OpenIdConnectOptions>
    {
        public OpenIdConnectOptions CurrentValue => options;

        public OpenIdConnectOptions Get(string? name) => options;

        public IDisposable? OnChange(Action<OpenIdConnectOptions, string?> listener) => null;
    }
}