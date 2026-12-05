using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace HomeBuild.Api.Auth;

/// <summary>C4 Lab 3: Cognito access tokens, validated by JWT bearer authentication.</summary>
internal static class AuthSetup
{
    public const string RoleClaim = "cognito:groups";

    public static IServiceCollection AddHomeBuildAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = configuration["Cognito:Issuer"];
                options.MapInboundClaims = false; // keep Cognito's claim names
                options.TokenValidationParameters.ValidateAudience = false; // no aud in Cognito access tokens: client_id is checked instead
                options.TokenValidationParameters.RoleClaimType = RoleClaim;
                // Cognito access tokens carry token_use and client_id instead of aud: check both explicitly.
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        var allowed = configuration.GetSection("Cognito:AllowedClientIds").Get<string[]>() ?? [];
                        var principal = context.Principal!;
                        if (principal.FindFirst("token_use")?.Value != "access")
                        {
                            context.Fail("Only access tokens are accepted.");
                        }
                        else if (principal.FindFirst("client_id")?.Value is not { } clientId || !allowed.Contains(clientId, StringComparer.Ordinal))
                        {
                            context.Fail("The token was issued to a client that is not allowed.");
                        }

                        return Task.CompletedTask;
                    },
                };
            });
        // Every endpoint needs a signed-in user unless it opts out with AllowAnonymous (the public catalogue reads).
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            // C4 Lab 4: a role that may never perform an action gets 403 here, before the endpoint runs.
            .AddPolicy(Policies.CanManageCatalogue, p => p.RequireRole(Roles.Admin))
            .AddPolicy(Policies.CanReserve, p => p.RequireRole(Roles.Buyer, Roles.SalesAgent))
            .AddPolicy(Policies.CanReserveForOthers, p => p.RequireRole(Roles.SalesAgent))
            .AddPolicy(Policies.CanReadReservations, p => p.RequireRole(Roles.Buyer, Roles.SalesAgent, Roles.Admin))
            .AddPolicy(Policies.CanReadDeposits, p => p.RequireRole(Roles.Buyer, Roles.Admin))
            // C5 Lab 6: the staff board and the buyer's progress.
            .AddPolicy(Policies.CanViewBoard, p => p.RequireRole(Roles.SiteManager, Roles.Admin))
            .AddPolicy(Policies.CanReadOwnProgress, p => p.RequireRole(Roles.Buyer))
            .AddPolicy(Policies.CanWorkOnSite, p => p.RequireRole(Roles.SiteManager, Roles.Admin))
            .AddPolicy(Policies.CanCorrectMilestones, p => p.RequireRole(Roles.Admin));
        // Singleton: stateless.
        services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, Modules.Sales.ReservationAccessHandler>();
        return services;
    }
}
