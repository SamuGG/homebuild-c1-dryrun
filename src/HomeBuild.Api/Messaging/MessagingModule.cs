using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Messaging;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Messaging;

internal static class MessagingModule
{
    /// <summary>C9 Lab 2: the transport (HomeBuild.Messaging), one relay per module outbox, and Payments' consumer.</summary>
    public static IServiceCollection AddMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMessagingTransport(configuration);
        services.AddDbContext<PaymentsOutboxContext>(o => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure())
            .UseSnakeCaseNamingConvention());
        services.AddOutboxRelay<ConstructionDbContext>();
        services.AddOutboxRelay<SalesDbContext>();
        services.AddOutboxRelay<PaymentsOutboxContext>();
        services.AddSingleton<PaymentsConsumer>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<PaymentsConsumer>());
        services.AddSingleton<ScheduledConsumer>(); // C9 Lab 5
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<ScheduledConsumer>());
        return services;
    }
}