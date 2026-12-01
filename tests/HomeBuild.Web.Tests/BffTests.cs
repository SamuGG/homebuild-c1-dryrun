using System.Net;
using System.Security.Claims;
using HomeBuild.Web.Auth;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace HomeBuild.Web.Tests;

/// <summary>C5 Lab 4 acceptance tests that need no Cognito (CI runs these; the Playwright test is opt-in).</summary>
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

    private sealed class SignedIn(string sessionId) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([new Claim(TokenStore.SessionClaim, sessionId)], "test"))));
    }

    private sealed class TokenEndpoint : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            var form = await request.Content!.ReadAsStringAsync(cancellationToken);
            await Assert.That(form).Contains("grant_type=refresh_token");
            await Assert.That(request.Headers.Authorization?.Scheme).IsEqualTo("Basic"); // confidential client
            await Task.Delay(50, cancellationToken); // long enough for the second caller to queue behind the first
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

    [Test]
    public async Task Expired_access_token_is_refreshed_once(CancellationToken cancellationToken)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-11-30T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var store = new TokenStore(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
        await store.SetAsync("s1", new SessionTokens("old-access", "refresh-1", clock.GetUtcNow().AddMinutes(-1)), cancellationToken);
        var oidc = new OpenIdConnectOptions
        {
            ClientId = "web",
            ClientSecret = "test-secret",
            ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration { TokenEndpoint = "https://idp.test/oauth2/token" }),
        };
        var monitor = new StaticMonitor(oidc);
        var endpoint = new TokenEndpoint();
        using var first = new TokenService(new SignedIn("s1"), store, monitor, new Factory(endpoint), clock, NullLogger<TokenService>.Instance);
        using var second = new TokenService(new SignedIn("s1"), store, monitor, new Factory(endpoint), clock, NullLogger<TokenService>.Instance);

        var tokens = await Task.WhenAll(first.GetAccessTokenAsync(CancellationToken.None), second.GetAccessTokenAsync(CancellationToken.None));

        await Assert.That(string.Join(",", tokens)).IsEqualTo("new-access,new-access");
        await Assert.That(endpoint.Calls).IsEqualTo(1);
        var stored = await store.GetAsync("s1", cancellationToken);
        await Assert.That((stored!.AccessToken, stored.RefreshToken)).IsEqualTo(("new-access", "refresh-1"));
    }

    private sealed class StaticMonitor(OpenIdConnectOptions options) : IOptionsMonitor<OpenIdConnectOptions>
    {
        public OpenIdConnectOptions CurrentValue => options;

        public OpenIdConnectOptions Get(string? name) => options;

        public IDisposable? OnChange(Action<OpenIdConnectOptions, string?> listener) => null;
    }
}
