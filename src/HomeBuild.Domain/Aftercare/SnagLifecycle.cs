namespace HomeBuild.Domain.Aftercare;

/// <summary>What a party asks to do to a snag.</summary>
public enum SnagAction
{
    Report,
    Acknowledge,
    Schedule,
    Fix,
    Confirm,
    Close,
    Dispute,
}

/// <summary>Who acts on a snag: its home's buyer, or the site manager of its development.</summary>
public enum SnagActor
{
    Buyer,
    SiteManager,
}

/// <summary>
/// C10 Lab 3: a snag's state. Closed: only this assembly can add a state, so a switch over it is exhaustive. The allowed
/// moves between states are <see cref="SnagLifecycle.Transitions"/>, not methods on each state, so the table the tests
/// read is the one the code runs.
/// </summary>
public closed record class SnagState
{
    public string Name => GetType().Name;

    public static readonly IReadOnlyList<SnagState> All =
        [new Draft(), new Reported(), new Acknowledged(), new Scheduled(), new Fixed(), new SnagConfirmed(), new Closed(), new Disputed()];

    /// <summary>The stored name back to the state (names are what the database and the DTOs carry).</summary>
    public static SnagState Parse(string name) => All.FirstOrDefault(s => s.Name == name)
        ?? throw new ArgumentOutOfRangeException(nameof(name), name, "Not a snag state.");
}

public sealed record Draft : SnagState;
public sealed record Reported : SnagState;
public sealed record Acknowledged : SnagState;
public sealed record Scheduled : SnagState;
public sealed record Fixed : SnagState;

/// <summary>"Confirmed" by the buyer; named apart from the reservation's <see cref="HomeBuild.Domain.Confirmed"/>.</summary>
public sealed record SnagConfirmed : SnagState;
public sealed record Closed : SnagState;
public sealed record Disputed : SnagState;

/// <summary>One row of the table: (state, action, actor) → new state.</summary>
public sealed record SnagTransition(SnagState From, SnagAction Action, SnagActor Actor, SnagState To);

public sealed record SnagMoved(SnagTransition Transition);

/// <summary>The action isn't allowed from this state at all, for anyone.</summary>
public sealed record SnagActionNotAllowed(SnagState From, SnagAction Action, string Reason);

/// <summary>The action is allowed from this state, but by the other party.</summary>
public sealed record SnagWrongActor(SnagState From, SnagAction Action, SnagActor Actor, string Reason);

public union SnagTransitionResult(SnagMoved, SnagActionNotAllowed, SnagWrongActor);

/// <summary>C10 Lab 3: the snag lifecycle as a table. The actor in a row performs the transition into its new state.</summary>
public static class SnagLifecycle
{
    public static readonly IReadOnlyList<SnagTransition> Transitions =
    [
        new(new Draft(), SnagAction.Report, SnagActor.Buyer, new Reported()),
        new(new Reported(), SnagAction.Acknowledge, SnagActor.SiteManager, new Acknowledged()),
        new(new Acknowledged(), SnagAction.Schedule, SnagActor.SiteManager, new Scheduled()),
        new(new Scheduled(), SnagAction.Fix, SnagActor.SiteManager, new Fixed()),
        new(new Fixed(), SnagAction.Confirm, SnagActor.Buyer, new SnagConfirmed()),
        new(new SnagConfirmed(), SnagAction.Close, SnagActor.SiteManager, new Closed()),
        new(new Fixed(), SnagAction.Dispute, SnagActor.Buyer, new Disputed()),
        new(new Disputed(), SnagAction.Schedule, SnagActor.SiteManager, new Scheduled()),
    ];

    public static SnagTransitionResult Apply(SnagState from, SnagAction action, SnagActor actor)
    {
        var row = Transitions.FirstOrDefault(t => t.From == from && t.Action == action);
        if (row is null)
        {
            return new SnagActionNotAllowed(from, action, $"A {from.Name} snag can't be {Past(action)}.");
        }

        return row.Actor == actor
            ? new SnagMoved(row)
            : new SnagWrongActor(from, action, actor, $"Only the {(row.Actor == SnagActor.Buyer ? "buyer" : "site manager")} can do that.");
    }

    private static string Past(SnagAction action) => action switch
    {
        SnagAction.Report => "reported",
        SnagAction.Acknowledge => "acknowledged",
        SnagAction.Schedule => "scheduled",
        SnagAction.Fix => "marked fixed",
        SnagAction.Confirm => "confirmed",
        SnagAction.Close => "closed",
        SnagAction.Dispute => "disputed",
        _ => action.ToString().ToLowerInvariant(),
    };
}
