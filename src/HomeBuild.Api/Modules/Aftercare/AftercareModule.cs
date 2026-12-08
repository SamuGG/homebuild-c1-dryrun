using HomeBuild.Api.Tenancy;
using HomeBuild.Messaging;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HomeBuild.Api.Modules.Aftercare;

/// <summary>C10 Lab 3: how long the defects period runs after handover (default two years).</summary>
internal sealed class AftercareOptions
{
    public int DefectsPeriodMonths { get; set; } = 24;

    /// <summary>C10 Lab 4: how long a photo's pre-signed GET URL works (five minutes; the expiry test sets a few seconds).</summary>
    public int PhotoUrlSeconds { get; set; } = 300;

    /// <summary>C10 Lab 5: bank holidays (London dates), not working days. Configuration, so each year is a settings change.</summary>
    public List<DateOnly> BankHolidays { get; set; } = [];
}

/// <summary>C10 Lab 3: handover and snags after a home is finished. Owns schema <c>aftercare</c>.</summary>
internal static class AftercareModule
{
    public const string Name = "Aftercare";

    public static IServiceCollection AddAftercareModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<AftercareDbContext>((sp, o) => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", AftercareDbContext.Schema))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<HomeBuild.Payments.Infrastructure.TrackOpenTransactions>(),
                sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>()));
        services.AddOutboxRelay<AftercareDbContext>();
        services.Configure<AftercareOptions>(configuration.GetSection("Aftercare"));
        services.AddAftercareClock(); // C10 Lab 6
        services.AddScoped<Snags>();
        // C10 Lab 5: the time rules, reminders on the scheduled queue (in memory without the scheduling stack's outputs).
        services.AddSingleton(sp => new HomeBuild.Domain.Aftercare.AftercareTime(
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AftercareOptions>>().Value.BankHolidays.ToHashSet()));
        services.AddSingleton<InMemorySnagSchedules>();
        services.AddSingleton<ISnagSchedules>(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<HomeBuild.Api.Modules.Sales.SchedulingOptions>>().Value.UsesAws
            ? ActivatorUtilities.CreateInstance<EventBridgeSnagSchedules>(sp)
            : sp.GetRequiredService<InMemorySnagSchedules>());
        services.AddScoped<SnagReminderScheduling>();
        services.AddScoped<SnagReminderHandler>();
        services.TryAddSingleton<HomeBuild.Api.Storage.UploadSigner>();
        services.AddSingleton<HomeBuild.Api.Storage.IObjectUrlSigner, HomeBuild.Api.Storage.S3ObjectUrlSigner>(); // C10 Lab 4
        return services;
    }

    public static IEndpointRouteBuilder MapAftercare(this IEndpointRouteBuilder app) => app.MapHandover().MapSnags().MapSnagPhotos();
}