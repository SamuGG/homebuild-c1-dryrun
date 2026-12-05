using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Tenancy;

internal static class TenancyServices
{
    public static IServiceCollection AddTenancy(this IServiceCollection services, IConfiguration configuration)
    {
        // Scoped: one tenant per request; ITenantContext is the read-only view of the same instance.
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        // Scoped: they read the request's tenant.
        services.AddScoped<TenantTransactionInterceptor>();
        services.AddScoped<TenantCommandInterceptor>();
        // C4 Lab 5: memberships, read as the app role (the table has no RLS: it's how the tenant is found).
        services.AddDbContext<TenancyDbContext>(o => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", "tenancy"))
            .UseSnakeCaseNamingConvention());
        // Scoped: caches the lookup for one request.
        services.AddScoped<Microsoft.AspNetCore.Authentication.IClaimsTransformation, TenantClaimsTransformation>();
        return services;
    }
}
