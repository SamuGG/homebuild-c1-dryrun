using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace HomeBuild.Web.Auth;

/// <summary>C5 Lab 4: Cognito sign-in through a backend-for-frontend. The browser gets only an HttpOnly session cookie.</summary>
public static class BffSetup
{
    private static readonly string[] Scopes = ["openid", "email", "profile"];

    public static IServiceCollection AddBff(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddDistributedMemoryCache();
        services.AddHttpContextAccessor();
        services.AddSingleton<TokenStore>();
        services.AddScoped<TokenService>();
        services.AddSingleton(TimeProvider.System);
        services.AddHttpClient("token-endpoint");
        services.AddCascadingAuthenticationState();

        services.AddAuthentication(o =>
            {
                o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                // Unauthenticated page requests go to /login first, which then challenges Cognito.
                o.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(o =>
            {
                o.LoginPath = "/login";
                o.Cookie.HttpOnly = true;
                // Secure and __Host- everywhere except local development over plain http: Safari (unlike Chrome) won't
                // store a Secure cookie for http://localhost, and the sign-in then loops between /login and Cognito.
                var plainHttpDev = environment.IsDevelopment() && configuration.GetValue("Bff:AllowInsecureDevCookie", true);
                o.Cookie.Name = plainHttpDev ? "homebuild-dev" : "__Host-homebuild";
                o.Cookie.SecurePolicy = plainHttpDev ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.ExpireTimeSpan = TimeSpan.FromHours(8);
                // A session whose tokens are gone (store restarted or expired) is no session: sign in again, rather than
                // looking signed in while every API call goes out without a token.
                o.Events.OnValidatePrincipal = async context =>
                {
                    var store = context.HttpContext.RequestServices.GetRequiredService<TokenStore>();
                    if (context.Principal?.FindFirst(TokenStore.SessionClaim)?.Value is not { } sid
                        || await store.GetAsync(sid, context.HttpContext.RequestAborted) is null)
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    }
                };
                o.Events.OnSigningOut = async context =>
                {
                    if (context.HttpContext.User.FindFirst(TokenStore.SessionClaim)?.Value is { } sid)
                    {
                        await context.HttpContext.RequestServices.GetRequiredService<TokenStore>().RemoveAsync(sid, context.HttpContext.RequestAborted);
                    }
                };
            })
            .AddOpenIdConnect(o =>
            {
                o.Authority = configuration["Cognito:Issuer"];
                o.ClientId = configuration["Cognito:ClientId"];
                o.ClientSecret = configuration["Cognito:ClientSecret"];
                o.ResponseType = "code";
                o.UsePkce = true;
                o.SaveTokens = false; // tokens go to the server-side store, not into the cookie
                o.MapInboundClaims = false;
                o.Scope.Clear();
                foreach (var scope in Scopes)
                {
                    o.Scope.Add(scope);
                }

                o.TokenValidationParameters.NameClaimType = "email";
                o.TokenValidationParameters.RoleClaimType = "cognito:groups";

                o.Events.OnTokenValidated = async context =>
                {
                    var response = context.TokenEndpointResponse!;
                    var sessionId = Guid.NewGuid().ToString("N");
                    var expiresIn = int.TryParse(response.ExpiresIn, out var seconds) ? seconds : 3600;
                    var clock = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
                    await context.HttpContext.RequestServices.GetRequiredService<TokenStore>().SetAsync(sessionId,
                        new SessionTokens(response.AccessToken, response.RefreshToken, clock.GetUtcNow().AddSeconds(expiresIn)), context.HttpContext.RequestAborted);
                    ((ClaimsIdentity)context.Principal!.Identity!).AddClaim(new Claim(TokenStore.SessionClaim, sessionId));
                };

                // Cognito's discovery document has no end_session_endpoint: build its /logout URL.
                o.Events.OnRedirectToIdentityProviderForSignOut = context =>
                {
                    var domain = configuration["Cognito:Domain"];
                    var returnTo = $"{context.Request.Scheme}://{context.Request.Host}/";
                    context.Response.Redirect($"{domain}/logout?client_id={Uri.EscapeDataString(o.ClientId!)}&logout_uri={Uri.EscapeDataString(returnTo)}");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        services.AddAuthorization();
        return services;
    }

    public static IEndpointRouteBuilder MapBffEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/login", (string? returnUrl) => TypedResults.Challenge(
            new AuthenticationProperties { RedirectUri = returnUrl is { } url && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) ? url : "/" },
            [OpenIdConnectDefaults.AuthenticationScheme]));
        // A POST with the antiforgery token, so another site can't sign the user out.
        app.MapPost("/logout", () => TypedResults.SignOut(
            new AuthenticationProperties { RedirectUri = "/" },
            [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]))
            .WithMetadata(new Microsoft.AspNetCore.Antiforgery.RequireAntiforgeryTokenAttribute());
        return app;
    }
}
