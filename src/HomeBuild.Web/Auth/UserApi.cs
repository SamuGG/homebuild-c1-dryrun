namespace HomeBuild.Web.Auth;

/// <summary>
/// C5 Lab 5 fix: an HttpClient for the API on behalf of the signed-in user, built in the caller's DI scope (the SSR request
/// or the circuit). IHttpClientFactory builds AddHttpMessageHandler handlers in a scope of its own, where the component's
/// AuthenticationStateProvider isn't set ("Do not call GetAuthenticationStateAsync outside of the DI scope for a Razor component").
/// </summary>
public sealed class UserApi(TokenService tokens, IHttpMessageHandlerFactory handlers, IConfiguration configuration)
{
    public HttpClient CreateClient() =>
        // The factory's pooled handler is shared, so it isn't disposed with this client.
        new(new AccessTokenHandler(tokens) { InnerHandler = handlers.CreateHandler("api") }, disposeHandler: false)
        {
            BaseAddress = new Uri(configuration["Api:BaseUrl"]!),
        };
}
