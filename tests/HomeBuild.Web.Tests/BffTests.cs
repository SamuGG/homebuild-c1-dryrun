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
    [Fact]
    public async Task Signed_out_user_is_redirected_to_login_for_my_home()
    {
        await using var web = new WebFactory(new FakeCatalogue());
        using var client = web.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/my-home", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login", response.Headers.Location!.AbsolutePath);
        Assert.Contains("ReturnUrl=%2Fmy-home", response.Headers.Location.Query, StringComparison.Ordinal);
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
            Assert.Contains("grant_type=refresh_token", form, StringComparison.Ordinal);
            Assert.Equal("Basic", request.Headers.Authorization?.Scheme); // confidential client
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

    [Fact]
    public async Task Expired_access_token_is_refreshed_once()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-11-30T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var store = new TokenStore(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
        await store.SetAsync("s1", new SessionTokens("old-access", "refresh-1", clock.GetUtcNow().AddMinutes(-1)), TestContext.Current.CancellationToken);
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

        Assert.Equal(["new-access", "new-access"], tokens);
        Assert.Equal(1, endpoint.Calls);
        var stored = await store.GetAsync("s1", TestContext.Current.CancellationToken);
        Assert.Equal(("new-access", "refresh-1"), (stored!.AccessToken, stored.RefreshToken));
    }

    private sealed class StaticMonitor(OpenIdConnectOptions options) : IOptionsMonitor<OpenIdConnectOptions>
    {
        public OpenIdConnectOptions CurrentValue => options;

        public OpenIdConnectOptions Get(string? name) => options;

        public IDisposable? OnChange(Action<OpenIdConnectOptions, string?> listener) => null;
    }
}
