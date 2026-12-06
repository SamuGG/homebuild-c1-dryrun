using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HomeBuild.Messaging;

public static class MessagingServices
{
    /// <summary>
    /// C9 Lab 2–3: SNS and SQS when <c>Messaging:TopicArn</c> is set, otherwise the in-memory bus. The choice is made when the
    /// services are first resolved, from <see cref="MessagingOptions"/>: configuration read while registering doesn't yet
    /// include a test host's overrides, so a developer's user-secrets topic won there.
    /// </summary>
    public static IServiceCollection AddMessagingTransport(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MessagingOptions>(configuration.GetSection("Messaging"));
        services.AddSingleton<InMemoryMessageBus>();
        services.AddSingleton<IMessagePublisher>(sp => Options(sp).UsesAws
            ? ActivatorUtilities.CreateInstance<SnsMessagePublisher>(sp, Options(sp))
            : sp.GetRequiredService<InMemoryMessageBus>());
        services.AddSingleton<IQueueClient>(sp => Options(sp).UsesAws
            ? ActivatorUtilities.CreateInstance<SqsQueueClient>(sp, Options(sp))
            : sp.GetRequiredService<InMemoryMessageBus>());
        return services;
    }

    /// <summary>
    /// A relay for one outbox, as a hosted service. <c>AddSingleton&lt;IHostedService&gt;</c>, not <c>AddHostedService</c>,
    /// which keeps one hosted service per implementation type, so a second registration of the same class never runs.
    /// </summary>
    public static IServiceCollection AddOutboxRelay<TContext>(this IServiceCollection services)
        where TContext : Microsoft.EntityFrameworkCore.DbContext, IHasOutbox
    {
        services.AddSingleton<OutboxRelay<TContext>>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<OutboxRelay<TContext>>());
        return services;
    }

    private static MessagingOptions Options(IServiceProvider sp) => sp.GetRequiredService<IOptions<MessagingOptions>>().Value;
}
