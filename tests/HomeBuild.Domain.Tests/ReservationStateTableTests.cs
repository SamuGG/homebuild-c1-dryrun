using HomeBuild.Testing;

namespace HomeBuild.Domain.Tests;

/// <summary>
/// C6 Lab 2: every (state, action) pair of a reservation, in one table. A new state or a new transition method fails
/// <see cref="Table_covers_every_state_and_action"/> until it has rows.
/// </summary>
public sealed class ReservationStateTableTests
{
    // Expire has two cases: before the hold ends ("expire early") and once it has ("expire due").
    private static readonly Dictionary<string, Func<Reservation, TransitionResult>> Actions = new()
    {
        ["expire early"] = r => r.Expire(r.ExpiresAt.AddTicks(-1)),
        ["expire due"] = r => r.Expire(r.ExpiresAt),
        ["confirm"] = r => r.Confirm(r.ReservedAt.AddHours(2)),
        ["cancel"] = r => r.Cancel(r.ReservedAt.AddHours(2)),
        ["confirmlate"] = r => r.ConfirmLate(r.ReservedAt.AddDays(8)), // C8 Lab 5
    };

    private static readonly Dictionary<string, Func<ReservationBuilder, ReservationBuilder>> States = new()
    {
        [nameof(Held)] = b => b,
        [nameof(Expired)] = b => b.Expired(),
        [nameof(Confirmed)] = b => b.Confirmed(),
        [nameof(Cancelled)] = b => b.Cancelled(),
    };

    // The expected result of every (state, action) pair: the state it moves to, or null when the transition is refused.
    private static readonly Dictionary<(string State, string Action), string?> Expected = new()
    {
        [(nameof(Held), "expire early")] = null,
        [(nameof(Held), "expire due")] = nameof(Expired),
        [(nameof(Held), "confirm")] = nameof(Confirmed),
        [(nameof(Held), "confirmlate")] = null,
        [(nameof(Held), "cancel")] = nameof(Cancelled),
        [(nameof(Expired), "expire early")] = null,
        [(nameof(Expired), "expire due")] = null,
        [(nameof(Expired), "confirm")] = null,
        [(nameof(Expired), "confirmlate")] = nameof(Confirmed),
        [(nameof(Expired), "cancel")] = null,
        [(nameof(Confirmed), "expire early")] = null,
        [(nameof(Confirmed), "expire due")] = null,
        [(nameof(Confirmed), "confirm")] = null,
        [(nameof(Confirmed), "confirmlate")] = null,
        [(nameof(Confirmed), "cancel")] = nameof(Cancelled), // C4 Lab 4: staff cancel after the deposit
        [(nameof(Cancelled), "expire early")] = null,
        [(nameof(Cancelled), "expire due")] = null,
        [(nameof(Cancelled), "confirm")] = null,
        [(nameof(Cancelled), "confirmlate")] = null,
        [(nameof(Cancelled), "cancel")] = null,
    };

    private static IEnumerable<string> StateNames() =>
        typeof(ReservationState).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(ReservationState))).Select(t => t.Name).Order(StringComparer.Ordinal);

    // A row for every (state, action) pair, from reflection and the actions table; a pair missing from Expected throws, so a
    // new state or action fails until it has an expected result.
    public static IEnumerable<TestDataRow<(string State, string Action, string? To)>> Table()
    {
        foreach (var state in StateNames())
        {
            foreach (var action in Actions.Keys)
            {
                var to = Expected[(state, action)];
                yield return new((state, action, to), DisplayName: $"{state} → {action} → {to ?? "refused"}");
            }
        }
    }

    [Test]
    [MethodDataSource(nameof(Table))]
    public async Task Transition(string state, string action, string? to)
    {
        var reservation = States[state](AReservation()).Build();

        var result = Actions[action](reservation);

        if (to is null)
        {
            await Assert.That(result.Value).IsTypeOf<InvalidTransition>();
            await Assert.That(reservation.State.GetType().Name).IsEqualTo(state); // a refused transition changes nothing
        }
        else
        {
            await Assert.That((await Assert.That(result.Value).IsTypeOf<Transitioned>())!.To.GetType().Name).IsEqualTo(to);
            await Assert.That(reservation.State.GetType().Name).IsEqualTo(to);
        }
    }

    [Test]
    public async Task Table_covers_every_state_and_action()
    {
        var states = StateNames().ToList();
        var methods = typeof(Reservation).GetMethods().Where(m => m.ReturnType == typeof(TransitionResult)).Select(m => m.Name.ToLowerInvariant()).Order(StringComparer.Ordinal).ToList();

        await Assert.That(States.Keys.Order(StringComparer.Ordinal)).IsEquivalentTo(states);
        await Assert.That(Actions.Keys.Select(a => a.Split(' ')[0]).Distinct().Order(StringComparer.Ordinal)).IsEquivalentTo(methods);
        foreach (var pair in from s in states from a in Actions.Keys select (s, a))
        {
            await Assert.That(Expected.ContainsKey(pair)).IsTrue().Because($"no expected result for {pair}");
        }
    }
}
