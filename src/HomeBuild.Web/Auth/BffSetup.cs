using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Web.Auth;

/// <summary>Cognito sign-in through a backend-for-frontend. The browser gets only an HttpOnly session cookie.</summary>
public static class BffSetup
{
    private static readonly string[] Scopes = ["openid", "email", "profile"];

    public static IServiceCollection AddBff(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<TokenRefresher>();
        services.AddScoped<CircuitTokens>();
        services.AddScoped<UserTokens>();
        services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler, TokenCircuitHandler>();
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
                // SaveTokens keeps the tokens in this (encrypted) cookie; refresh them here before they expire.
                o.Events.OnValidatePrincipal = CookieTokenRefresh.ValidateAsync;
            })
            .AddOpenIdConnect(o =>
            {
                o.Authority = configuration["Cognito:Issuer"];
                o.ClientId = configuration["Cognito:ClientId"];
                o.ClientSecret = configuration["Cognito:ClientSecret"];
                o.ResponseType = "code";
                o.UsePkce = true;
                o.SaveTokens = true; // the tokens go into the encrypted, HttpOnly cookie: only this server can read them
                o.MapInboundClaims = false;
                o.Scope.Clear();
                foreach (var scope in Scopes)
                {
                    o.Scope.Add(scope);
                }

                o.TokenValidationParameters.NameClaimType = "email";
                o.TokenValidationParameters.RoleClaimType = "cognito:groups";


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

    /// <summary>Where to go after signing in: only within this site, or a link to /login could send users anywhere.</summary>
    public static string LocalReturnUrl(string? returnUrl) =>
        RedirectHttpResult.IsLocalUrl(returnUrl) ? returnUrl! : "/";

    public static IEndpointRouteBuilder MapBffEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/login", (string? returnUrl) => TypedResults.Challenge(
            new AuthenticationProperties { RedirectUri = LocalReturnUrl(returnUrl) },
            [OpenIdConnectDefaults.AuthenticationScheme]));
        // A POST with the antiforgery token, so another site can't sign the user out.
        app.MapPost("/logout", () => TypedResults.SignOut(
            new AuthenticationProperties { RedirectUri = "/" },
            [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]))
            .WithMetadata(new Microsoft.AspNetCore.Antiforgery.RequireAntiforgeryTokenAttribute());
        return app;
    }
}