using HomeBuild.Domain.Aftercare;

namespace HomeBuild.Testing;

/// <summary>
/// C10 Lab 3: the brief's snag transitions, (state, action, actor) → new state, written out from the doc. Tests compare the
/// code's <see cref="SnagLifecycle.Transitions"/> against this, so a row added to the code's table fails them (the Break).
/// </summary>
public static class SnagSpec
{
    public static readonly IReadOnlyDictionary<(string State, SnagAction Action, SnagActor Actor), string> Transitions =
        new Dictionary<(string, SnagAction, SnagActor), string>
        {
            [("Draft", SnagAction.Report, SnagActor.Buyer)] = "Reported",
            [("Reported", SnagAction.Acknowledge, SnagActor.SiteManager)] = "Acknowledged",
            [("Acknowledged", SnagAction.Schedule, SnagActor.SiteManager)] = "Scheduled",
            [("Scheduled", SnagAction.Fix, SnagActor.SiteManager)] = "Fixed",
            [("Fixed", SnagAction.Confirm, SnagActor.Buyer)] = "SnagConfirmed",
            [("SnagConfirmed", SnagAction.Close, SnagActor.SiteManager)] = "Closed",
            [("Fixed", SnagAction.Dispute, SnagActor.Buyer)] = "Disputed",
            [("Disputed", SnagAction.Schedule, SnagActor.SiteManager)] = "Scheduled",
        };

    /// <summary>True if the brief lets someone (either party) do this action from this state.</summary>
    public static bool AllowedFrom(string state, SnagAction action) => Transitions.Keys.Any(k => k.State == state && k.Action == action);
}
