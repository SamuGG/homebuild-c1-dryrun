using HomeBuild.Api.Events;
using HomeBuild.Api.Modules.Payments.CreateDepositSession;
using HomeBuild.Api.Modules.Payments.ListOverdue;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain.Construction;
using HomeBuild.Payments;
using HomeBuild.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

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
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", "payments").MigrationsAssembly("HomeBuild.Api"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<HomeBuild.Payments.Infrastructure.TrackOpenTransactions>(), sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>()));
        services.AddScoped<IUnitPricing, CatalogueUnitPricing>();
        services.AddScoped<IStageSchedules, KeyedStageSchedules>();
        services.AddScoped(sp => PaymentsInfrastructure.CreateStore(sp.GetRequiredService<PaymentsDbContext>()));
        services.AddScoped(sp => StagePayments.Create(sp.GetRequiredService<IUnitPricing>(), sp.GetRequiredService<IStageSchedules>(), sp.GetRequiredService<IPaymentStore>()));
        // C8 Lab 1: Stripe behind the gateway port. The key comes from user-secrets; the test host clears Payments:* and
        // replaces IStripeClient with one over a stub HTTP handler, so no test calls Stripe unless it opts in.
        services.Configure<PaymentsOptions>(configuration.GetSection("Payments"));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<Stripe.IStripeClient>(sp =>
        {
            var payments = sp.GetRequiredService<IOptions<PaymentsOptions>>().Value;
            return new Stripe.StripeClient(payments.SecretKey is { Length: > 0 } key ? key : "sk_test_not_configured",
                apiBase: payments.ApiBase?.ToString().TrimEnd('/'));
        });
        services.AddScoped(sp => PaymentsInfrastructure.CreateStripeGateway(sp.GetRequiredService<Stripe.IStripeClient>(), sp.GetRequiredService<OpenTransactions>()));
        // C8 Lab 2: the webhook's records and the EF Core deposit ledger (replaces C6's in-memory one).
        services.AddScoped<DepositRecords>();
        services.AddScoped<RefundNotices>();
        services.AddScoped<LedgerReads>(); // C8 Lab 6
        services.AddSingleton<Reconciliation.Reconciler>();
        services.AddScoped<ILatePaymentNotices, RefundLatePaymentNotices>();
        services.AddScoped(sp => PaymentsInfrastructure.CreateLedger(sp.GetRequiredService<PaymentsDbContext>()));
        services.AddScoped(sp => StagePayments.CreatePayer(sp.GetRequiredService<IPaymentGateway>(), sp.GetRequiredService<IPaymentStore>(), sp.GetRequiredService<TimeProvider>()));
        // C9 Lab 2: the stage payment now comes from the payments queue (Messaging/PaymentsConsumer), not in process.
        services.AddScoped(sp => StagePayments.CreateOverdue(sp.GetRequiredService<IPaymentStore>()));
        return services;
    }

    public static IEndpointRouteBuilder MapPaymentsModule(this IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("").WithTags(Name);
        payments.MapListOverdue();
        payments.MapCreateDepositSession();
        return app;
    }
}
