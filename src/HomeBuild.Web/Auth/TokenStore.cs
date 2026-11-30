using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

namespace HomeBuild.Web.Auth;

/// <summary>The user's tokens, kept on the server and keyed by the session; the browser only holds the session cookie.</summary>
public sealed record SessionTokens(string AccessToken, string? RefreshToken, DateTimeOffset ExpiresAt);

/// <summary>C5 Lab 4: server-side token store over IDistributedCache (memory here; Redis or the database when scaled out).</summary>
public sealed class TokenStore(IDistributedCache cache)
{
    /// <summary>The claim that links a cookie session to its tokens.</summary>
    public const string SessionClaim = "hb_sid";

    private static string Key(string sessionId) => "tokens:" + sessionId;

    public async Task<SessionTokens?> GetAsync(string sessionId, CancellationToken cancellationToken) =>
        await cache.GetStringAsync(Key(sessionId), cancellationToken) is { } json ? JsonSerializer.Deserialize<SessionTokens>(json) : null;

    public Task SetAsync(string sessionId, SessionTokens tokens, CancellationToken cancellationToken) =>
        cache.SetStringAsync(Key(sessionId), JsonSerializer.Serialize(tokens),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1) }, cancellationToken); // the refresh token's lifetime

    public Task RemoveAsync(string sessionId, CancellationToken cancellationToken) => cache.RemoveAsync(Key(sessionId), cancellationToken);
}
