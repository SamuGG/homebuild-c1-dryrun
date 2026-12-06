using HomeBuild.Domain;
using HomeBuild.Domain.Construction;
using HomeBuild.Api.Modules.Construction.Diary;
using HomeBuild.Api.Modules.Construction.GetBoard;
using HomeBuild.Api.Modules.Construction.Milestones;
using HomeBuild.Api.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>C7 Lab 1: build progress per unit (the BuildProgress aggregate) and the staff board.</summary>
internal static class ConstructionModule
{
    public const string Name = "Construction";

    public static IServiceCollection AddConstructionModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ConstructionDbContext>((sp, o) => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", "construction"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<HomeBuild.Payments.Infrastructure.TrackOpenTransactions>(), sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>(),
                // C7 Lab 5: MilestoneCompleted goes to other modules' handlers after the transaction commits.
                sp.GetRequiredService<HomeBuild.Api.Events.DomainEventDispatcher>()));
        services.AddScoped<HomeBuild.Api.Events.DomainEventDispatcher>();
        services.AddScoped<IBuildProgressQueries, BuildProgressQueries>();
        services.AddScoped<ISiteQueries, SiteQueries>(); // C10 Lab 3
        services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, SiteAccessHandler>();
        services.AddSingleton<HomeBuild.Api.Storage.UploadSigner>();

        // C7 Lab 3: stage payment schedules, chosen per development by its StageSchedule key (as C2 did for deposits).
        services.AddKeyedSingleton<IStagePaymentSchedule>("percentage", new PercentageOfPrice(
            [(Milestone.Foundations, 10m), (Milestone.Frame, 20m), (Milestone.Roof, 30m), (Milestone.PracticalCompletion, 40m)]));
        services.AddKeyedSingleton<IStagePaymentSchedule>("fixed", new FixedStages(
            [(Milestone.Foundations, new Money(10_000m, "GBP")), (Milestone.Roof, new Money(20_000m, "GBP"))]));
        return services;
    }

    public static IEndpointRouteBuilder MapConstructionModule(this IEndpointRouteBuilder app)
    {
        var construction = app.MapGroup("").WithTags(Name);
        construction.MapGetBoard();
        construction.MapMilestones();
        construction.MapDiary();
        return app;
    }
}
