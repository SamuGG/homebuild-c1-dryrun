using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Options;

namespace HomeBuild.Web.Auth;

/// <summary>
/// C5 Lab 4: the signed-in user's access token, refreshed server-side when it has expired. The OIDC handler doesn't refresh,
/// so this posts grant_type=refresh_token to the discovery document's token_endpoint, once per session at a time.
/// It reads the user from AuthenticationStateProvider, which works in SSR requests and interactive circuits alike.
/// </summary>
public sealed partial class TokenService : IDisposable
{
    private readonly AuthenticationStateProvider authentication;
    private readonly TokenStore store;
    private readonly IOptionsMonitor<OpenIdConnectOptions> oidc;
    private readonly IHttpClientFactory http;
    private readonly TimeProvider clock;
    private readonly ILogger<TokenService> logger;
    private Task<AuthenticationState> state;

    public TokenService(AuthenticationStateProvider authentication, TokenStore store, IOptionsMonitor<OpenIdConnectOptions> oidc,
        IHttpClientFactory http, TimeProvider clock, ILogger<TokenService> logger, IHttpContextAccessor? request = null)
    {
        (this.authentication, this.store, this.oidc, this.http, this.clock, this.logger) = (authentication, store, oidc, http, clock, logger);
        // BL0013: follow the provider's changes (a circuit's user can change), rather than asking once and keeping a stale answer.
        authentication.AuthenticationStateChanged += OnStateChanged;
        try
        {
            state = authentication.GetAuthenticationStateAsync();
        }
        catch (InvalidOperationException) when (request?.HttpContext is { } context)
        {
            // C5 Lab 7: outside a Razor component (a minimal endpoint) the provider isn't set; the request's user is current.
            state = Task.FromResult(new AuthenticationState(context.User));
        }
    }

    private void OnStateChanged(Task<AuthenticationState> changed) => state = changed;

    public void Dispose() => authentication.AuthenticationStateChanged -= OnStateChanged;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing the access token failed with {Status}")]
    private static partial void RefreshFailed(ILogger logger, int status);

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Refreshing = new();
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(30);

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var user = (await state).User;
        if (user.FindFirst(TokenStore.SessionClaim)?.Value is not { } sessionId
            || await store.GetAsync(sessionId, cancellationToken) is not { } tokens)
        {
            return null;
        }

        if (tokens.ExpiresAt - Skew > clock.GetUtcNow())
        {
            return tokens.AccessToken;
        }

        var gate = Refreshing.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            // Another request may have refreshed while this one waited.
            tokens = await store.GetAsync(sessionId, cancellationToken) ?? tokens;
            if (tokens.ExpiresAt - Skew > clock.GetUtcNow())
            {
                return tokens.AccessToken;
            }

            if (tokens.RefreshToken is null || await RefreshAsync(tokens.RefreshToken, cancellationToken) is not { } refreshed)
            {
                await store.RemoveAsync(sessionId, cancellationToken);
                return null;
            }

            await store.SetAsync(sessionId, refreshed, cancellationToken);
            return refreshed.AccessToken;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<SessionTokens?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var options = oidc.Get(OpenIdConnectDefaults.AuthenticationScheme);
        var configuration = await options.ConfigurationManager!.GetConfigurationAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, configuration.TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
                ["client_id"] = options.ClientId!,
            }),
        };
        // A confidential client authenticates to Cognito's token endpoint with HTTP Basic.
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(options.ClientId!)}:{Uri.EscapeDataString(options.ClientSecret!)}")));
        using var response = await http.CreateClient("token-endpoint").SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            RefreshFailed(logger, (int)response.StatusCode);
            return null;
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var root = json.RootElement;
        // Cognito doesn't rotate refresh tokens unless rotation is on: keep the old one when none comes back.
        return new SessionTokens(
            root.GetProperty("access_token").GetString()!,
            root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : refreshToken,
            clock.GetUtcNow().AddSeconds(root.GetProperty("expires_in").GetInt32()));
    }
}
