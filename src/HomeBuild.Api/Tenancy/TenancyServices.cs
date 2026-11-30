namespace HomeBuild.Api.Tenancy;

internal static class TenancyServices
{
    public static IServiceCollection AddTenancy(this IServiceCollection services)
    {
        // Scoped: one tenant per request; ITenantContext is the read-only view of the same instance.
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        // Scoped: they read the request's tenant.
        services.AddScoped<TenantTransactionInterceptor>();
        services.AddScoped<TenantCommandInterceptor>();
        return services;
    }
}
