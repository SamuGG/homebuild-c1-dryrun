using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace HomeBuild.Web.Auth;

/// <summary>
/// C5 Lab 4: the signed-in user's access token for calls to the API. In a request (static SSR, a form post, a minimal
/// endpoint) it is the request's token: the cookie's OnValidatePrincipal has already refreshed it. In an interactive
/// circuit there is no request, so it comes from <see cref="CircuitTokens"/>, filled when the circuit starts.
/// </summary>
public sealed class UserTokens(CircuitTokens circuit, IHttpContextAccessor request)
{
    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) =>
        circuit.IsCircuit
            ? await circuit.GetAccessTokenAsync(cancellationToken)
            : request.HttpContext is { } context ? await context.GetTokenAsync("access_token") : null;
}

/// <summary>
/// The tokens of the user an interactive circuit belongs to, read from the authentication cookie of the request that
/// opened the circuit. A circuit can outlive its access token, so it refreshes in memory (the cookie is renewed on the
/// next request). Scoped: one per circuit.
/// </summary>
public sealed class CircuitTokens(TokenRefresher refresher, TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private string? accessToken;
    private string? refreshToken;
    private DateTimeOffset expiresAt;

    public bool IsCircuit { get; private set; }

    public void Set(string? access, string? refresh, DateTimeOffset expires) =>
        (IsCircuit, accessToken, refreshToken, expiresAt) = (true, access, refresh, expires);

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (accessToken is not null && expiresAt - CookieTokenRefresh.Window <= clock.GetUtcNow() && refreshToken is not null)
            {
                var refreshed = await refresher.RefreshAsync(refreshToken, cancellationToken);
                (accessToken, refreshToken, expiresAt) = refreshed is null
                    ? (null, null, default)
                    : (refreshed.AccessToken, refreshed.RefreshToken, refreshed.ExpiresAt);
            }

            return accessToken;
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();
}

/// <summary>Fills <see cref="CircuitTokens"/> from the request that opens the circuit (the only time one exists).</summary>
public sealed class TokenCircuitHandler(CircuitTokens tokens, IHttpContextAccessor request) : CircuitHandler
{
    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        if (request.HttpContext is { } context
            && await context.AuthenticateAsync() is { Succeeded: true, Properties: { } properties })
        {
            var expires = DateTimeOffset.TryParse(properties.GetTokenValue("expires_at"), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : default;
            tokens.Set(properties.GetTokenValue("access_token"), properties.GetTokenValue("refresh_token"), expires);
        }
        else
        {
            tokens.Set(null, null, default);
        }
    }
}
