using HomeBuild.Api.Modules.Construction;
using HomeBuild.Api.Modules.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Messaging;

internal static class MessagingModule
{
    /// <summary>
    /// C9 Lab 2: SNS and SQS when <c>Messaging:TopicArn</c> is set, otherwise the in-memory bus; one relay per outbox.
    /// The choice is made when the services are first resolved, from <see cref="MessagingOptions"/>, not here: configuration
    /// read while registering doesn't yet include a test host's overrides, so a developer's user-secrets topic won.
    /// </summary>
    public static IServiceCollection AddMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MessagingOptions>(configuration.GetSection("Messaging"));
        services.AddSingleton<InMemoryMessageBus>();
        services.AddSingleton<IMessagePublisher>(sp => Options(sp).UsesAws
            ? ActivatorUtilities.CreateInstance<SnsMessagePublisher>(sp, Options(sp))
            : sp.GetRequiredService<InMemoryMessageBus>());
        services.AddSingleton<IQueueClient>(sp => Options(sp).UsesAws
            ? ActivatorUtilities.CreateInstance<SqsQueueClient>(sp, Options(sp))
            : sp.GetRequiredService<InMemoryMessageBus>());

        // Lab 3: AddSingleton<IHostedService>, not AddHostedService, which keeps one per implementation type.
        services.AddDbContext<PaymentsOutboxContext>(o => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure())
            .UseSnakeCaseNamingConvention());
        AddRelay<ConstructionDbContext>(services);
        AddRelay<SalesDbContext>(services);
        AddRelay<PaymentsOutboxContext>(services);
        services.AddSingleton<PaymentsConsumer>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<PaymentsConsumer>());
        return services;
    }

    private static void AddRelay<TContext>(IServiceCollection services) where TContext : DbContext, IHasOutbox
    {
        services.AddSingleton<OutboxRelay<TContext>>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<OutboxRelay<TContext>>());
    }

    private static MessagingOptions Options(IServiceProvider sp) => sp.GetRequiredService<IOptions<MessagingOptions>>().Value;
}
