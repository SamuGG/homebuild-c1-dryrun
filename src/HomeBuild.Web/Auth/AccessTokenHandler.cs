using System.Net.Http.Headers;

namespace HomeBuild.Web.Auth;

/// <summary>C5 Lab 4: attaches the signed-in user's access token to calls to the API.</summary>
public sealed class AccessTokenHandler(TokenService tokens) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (await tokens.GetAccessTokenAsync(cancellationToken) is { } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
