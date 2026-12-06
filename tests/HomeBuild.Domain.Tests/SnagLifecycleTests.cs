using HomeBuild.Domain.Aftercare;
using HomeBuild.Testing;

namespace HomeBuild.Domain.Tests;

/// <summary>
/// C10 Lab 3: the snag lifecycle, every (state, action, actor). The expected rows are <see cref="SnagSpec"/>, written out from the brief, not
/// read from <see cref="SnagLifecycle.Transitions"/>: a test driven by the code's own table would agree with any row
/// added to it (Lab 3's Break).
/// </summary>
public sealed class SnagLifecycleTests
{
    private static IReadOnlyDictionary<(string State, SnagAction Action, SnagActor Actor), string> Spec => SnagSpec.Transitions;

    public static IEnumerable<Func<(string State, SnagAction Action, SnagActor Actor)>> EveryCombination() =>
        from state in SnagState.All
        from action in Enum.GetValues<SnagAction>()
        from actor in Enum.GetValues<SnagActor>()
        select (Func<(string, SnagAction, SnagActor)>)(() => (state.Name, action, actor));

    [Test]
    public async Task Code_table_is_the_brief_table()
    {
        var code = SnagLifecycle.Transitions.Select(t => $"{t.From.Name} {t.Action} {t.Actor} -> {t.To.Name}").Order();
        var spec = Spec.Select(kv => $"{kv.Key.State} {kv.Key.Action} {kv.Key.Actor} -> {kv.Value}").Order();
        await Assert.That(code).IsEquivalentTo(spec);
    }

    [Test]
    [MethodDataSource(nameof(EveryCombination))]
    public async Task Every_state_action_and_actor(string state, SnagAction action, SnagActor actor)
    {
        var result = SnagLifecycle.Apply(SnagState.Parse(state), action, actor);
        if (Spec.TryGetValue((state, action, actor), out var to))
        {
            await Assert.That(result is SnagMoved { Transition.To.Name: var moved } && moved == to).IsTrue();
        }
        else
        {
            // Refused: by the other party it's the wrong actor; otherwise not allowed from this state at all.
            var otherParty = Spec.Keys.Any(k => k.State == state && k.Action == action);
            await Assert.That(otherParty ? result is SnagWrongActor : result is SnagActionNotAllowed).IsTrue();
        }
    }
}
