using System.Collections.Concurrent;
using HomeBuild.Api.Events;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

namespace HomeBuild.Api.Modules.Extras;

/// <summary>C7 Lab 5: a stub. When the roof is on, a buyer may choose extras (kitchens, flooring); C10 builds the real feature.</summary>
internal static class ExtrasModule
{
    public const string Name = "Extras";

    public static IServiceCollection AddExtrasModule(this IServiceCollection services)
    {
        services.AddSingleton<ExtrasUnlocks>();
        services.AddScoped<IDomainEventHandler<MilestoneCompleted>, UnlockExtrasOnRoof>();
        return services;
    }
}

public sealed record ExtrasUnlocked(UnitId UnitId, DateTimeOffset At);

/// <summary>In memory until C10. One unlock per unit, so handling the same event twice has one effect.</summary>
internal sealed class ExtrasUnlocks
{
    private readonly ConcurrentDictionary<UnitId, ExtrasUnlocked> unlocked = new();

    public IReadOnlyCollection<ExtrasUnlocked> All => [.. unlocked.Values];

    public bool TryUnlock(ExtrasUnlocked unlock) => unlocked.TryAdd(unlock.UnitId, unlock);
}

internal sealed class UnlockExtrasOnRoof(ExtrasUnlocks unlocks) : IDomainEventHandler<MilestoneCompleted>
{
    public Task HandleAsync(MilestoneCompleted domainEvent, CancellationToken cancellationToken)
    {
        if (domainEvent.Milestone == Milestone.Roof)
        {
            unlocks.TryUnlock(new ExtrasUnlocked(domainEvent.UnitId, domainEvent.CompletedAt));
        }

        return Task.CompletedTask;
    }
}
