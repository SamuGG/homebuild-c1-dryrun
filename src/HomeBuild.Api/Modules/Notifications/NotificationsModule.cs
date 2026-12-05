using System.Collections.Concurrent;
using HomeBuild.Api.Events;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

namespace HomeBuild.Api.Modules.Notifications;

/// <summary>C7 Lab 5: a stub. Writes the buyer a message when a milestone completes; C10 sends real emails.</summary>
internal static class NotificationsModule
{
    public const string Name = "Notifications";

    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        services.AddSingleton<BuyerMessages>();
        services.AddScoped<IDomainEventHandler<MilestoneCompleted>, TellBuyerMilestoneCompleted>();
        return services;
    }
}

public sealed record BuyerMessage(UnitId UnitId, Milestone Milestone, string Text, DateTimeOffset At);

/// <summary>In memory until C10. Keyed by unit and milestone, so the same event twice writes one message.</summary>
internal sealed class BuyerMessages
{
    private readonly ConcurrentDictionary<(UnitId, Milestone), BuyerMessage> messages = new();

    public IReadOnlyCollection<BuyerMessage> All => [.. messages.Values];

    public bool TryWrite(BuyerMessage message) => messages.TryAdd((message.UnitId, message.Milestone), message);
}

internal sealed class TellBuyerMilestoneCompleted(BuyerMessages messages) : IDomainEventHandler<MilestoneCompleted>
{
    // Buyer words, as on the buyer's progress view: no site detail.
    private static readonly string[] Words = ["Groundwork is done", "The frame is up", "The roof is on", "Wiring and plumbing are in",
        "The walls are plastered", "The inside is finished", "Utilities are connected", "Your home is ready to hand over"];

    public Task HandleAsync(MilestoneCompleted domainEvent, CancellationToken cancellationToken)
    {
        messages.TryWrite(new BuyerMessage(domainEvent.UnitId, domainEvent.Milestone, Words[(int)domainEvent.Milestone], domainEvent.CompletedAt));
        return Task.CompletedTask;
    }
}
