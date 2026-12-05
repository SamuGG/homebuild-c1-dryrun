using HomeBuild.Api.Events;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain.Construction;
using HomeBuild.Payments;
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
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", "payments"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>()));
        services.AddScoped<IUnitPricing, CatalogueUnitPricing>();
        services.AddScoped<IStageSchedules, KeyedStageSchedules>();
        services.AddScoped<IStagePaymentLedger, EfStagePaymentLedger>();
        services.AddScoped(sp => StagePayments.Create(sp.GetRequiredService<IUnitPricing>(), sp.GetRequiredService<IStageSchedules>(), sp.GetRequiredService<IStagePaymentLedger>()));
        services.AddScoped<IDomainEventHandler<MilestoneCompleted>, RecordStagePaymentOnMilestoneCompleted>();
        return services;
    }
}
