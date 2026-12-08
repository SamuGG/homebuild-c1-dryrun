using System.Globalization;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace HomeBuild.Web.Auth;

/// <summary>
/// C5 Lab 4: the cookie's OnValidatePrincipal. With SaveTokens the tokens live in the encrypted cookie; when the access
/// token expires within a minute, refresh it, write the new tokens back and reissue the cookie. If the refresh fails,
/// the session is over: reject it, so the user signs in again.
/// </summary>
public static class CookieTokenRefresh
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var services = context.HttpContext.RequestServices;
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        if (context.Properties.GetTokenValue("expires_at") is { } value
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt)
            && expiresAt - Window > now)
        {
            return;
        }

        if (context.Properties.GetTokenValue("refresh_token") is not { } refreshToken
            || await services.GetRequiredService<TokenRefresher>().RefreshAsync(refreshToken, context.HttpContext.RequestAborted) is not { } refreshed)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        context.Properties.UpdateTokenValue("access_token", refreshed.AccessToken);
        context.Properties.UpdateTokenValue("refresh_token", refreshed.RefreshToken);
        if (refreshed.IdToken is { } idToken)
        {
            context.Properties.UpdateTokenValue("id_token", idToken);
        }

        // The same format SaveTokens writes.
        context.Properties.UpdateTokenValue("expires_at", refreshed.ExpiresAt.ToString("o", CultureInfo.InvariantCulture));
        context.ShouldRenew = true;
    }
}