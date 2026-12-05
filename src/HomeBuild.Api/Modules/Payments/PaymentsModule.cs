using HomeBuild.Api.Events;
using HomeBuild.Api.Modules.Payments.ListOverdue;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain.Construction;
using HomeBuild.Payments;
using HomeBuild.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Payments;

/// <summary>
/// C7 Lab 5: hosts Payments' core (HomeBuild.Payments.Core) in the API with real adapters: stage payments due, recorded in
/// schema <c>payments</c> when a milestone completes. Lab 6 adds MarkPaid and the gateway port. No endpoints yet.
/// </summary>
internal static class PaymentsModule
{
    public const string Name = "Payments";

    public static IServiceCollection AddPaymentsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<PaymentsDbContext>((sp, o) => o
            // C7 Lab 6: the context is the Infrastructure adapter's; its migrations stay in the host.
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "payments").MigrationsAssembly("HomeBuild.Api"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>()));
        services.AddScoped<IUnitPricing, CatalogueUnitPricing>();
        services.AddScoped<IStageSchedules, KeyedStageSchedules>();
        services.AddScoped(sp => PaymentsInfrastructure.CreateStore(sp.GetRequiredService<PaymentsDbContext>()));
        services.AddScoped(sp => StagePayments.Create(sp.GetRequiredService<IUnitPricing>(), sp.GetRequiredService<IStageSchedules>(), sp.GetRequiredService<IPaymentStore>()));
        // MarkPaid (IStagePaymentPayer) needs IPaymentGateway: C8 registers it with the Stripe adapter.
        services.AddScoped<IDomainEventHandler<MilestoneCompleted>, RecordStagePaymentOnMilestoneCompleted>();
        services.AddScoped(sp => StagePayments.CreateOverdue(sp.GetRequiredService<IPaymentStore>()));
        return services;
    }

    public static IEndpointRouteBuilder MapPaymentsModule(this IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("").WithTags(Name);
        payments.MapListOverdue();
        return app;
    }
}
