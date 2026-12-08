using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace HomeBuild.Web.Auth;

/// <summary>Tokens from a refresh. Cognito returns no refresh token unless rotation is on: then it stays the old one.</summary>
public sealed record RefreshedTokens(string AccessToken, string RefreshToken, string? IdToken, DateTimeOffset ExpiresAt);

/// <summary>
/// C5 Lab 4: the OIDC handler doesn't refresh, so this posts grant_type=refresh_token to the discovery document's
/// token_endpoint, authenticating the confidential client with HTTP Basic.
/// </summary>
public sealed partial class TokenRefresher(IOptionsMonitor<OpenIdConnectOptions> oidc, IHttpClientFactory http, TimeProvider clock, ILogger<TokenRefresher> logger)
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing the access token failed with {Status}")]
    private static partial void RefreshFailed(ILogger logger, int status);

    public async Task<RefreshedTokens?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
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
        return new RefreshedTokens(
            root.GetProperty("access_token").GetString()!,
            root.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { } newRefresh ? newRefresh : refreshToken,
            root.TryGetProperty("id_token", out var id) ? id.GetString() : null,
            clock.GetUtcNow().AddSeconds(root.GetProperty("expires_in").GetInt32()));
    }
}