using HomeBuild.Api.Modules.Construction.Diary;
using HomeBuild.Api.Modules.Construction.GetBoard;
using HomeBuild.Api.Modules.Construction.Milestones;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>Build progress per unit (the BuildProgress aggregate) and the staff board.</summary>
internal static class ConstructionModule
{
    public const string Name = "Construction";

    public static IServiceCollection AddConstructionModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ConstructionDbContext>((sp, o) => o
            .UseNpgsql(configuration.GetConnectionString("HomeBuild"), npgsql => npgsql.EnableRetryOnFailure().MigrationsHistoryTable("__ef_migrations_history", "construction"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<HomeBuild.Payments.Infrastructure.TrackOpenTransactions>(), sp.GetRequiredService<TenantTransactionInterceptor>(), sp.GetRequiredService<TenantCommandInterceptor>(),
                // MilestoneCompleted reaches other modules through the outbox, written in the milestone's own transaction.
                sp.GetRequiredService<HomeBuild.Api.Events.DomainEventOutbox>()));
        services.AddSingleton<HomeBuild.Api.Events.DomainEventOutbox>();
        services.AddScoped<IBuildProgressQueries, BuildProgressQueries>();
        services.AddScoped<ISiteQueries, SiteQueries>();
        services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, SiteAccessHandler>();
        services.AddSingleton<HomeBuild.Api.Storage.UploadSigner>();

        // Stage payment schedules, chosen per development by its StageSchedule key (as deposits are).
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