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
    };

    private static readonly Dictionary<string, Func<ReservationBuilder, ReservationBuilder>> States = new()
    {
        [nameof(Held)] = b => b,
        [nameof(Expired)] = b => b.Expired(),
        [nameof(Confirmed)] = b => b.Confirmed(),
        [nameof(Cancelled)] = b => b.Cancelled(),
    };

    // (state, action, the state it moves to, or null when the transition is refused)
    public static TheoryData<string, string, string?> Table =>
    [
        Row(nameof(Held), "expire early", null),
        Row(nameof(Held), "expire due", nameof(Expired)),
        Row(nameof(Held), "confirm", nameof(Confirmed)),
        Row(nameof(Held), "cancel", nameof(Cancelled)),
        Row(nameof(Expired), "expire early", null),
        Row(nameof(Expired), "expire due", null),
        Row(nameof(Expired), "confirm", null),
        Row(nameof(Expired), "cancel", null),
        Row(nameof(Confirmed), "expire early", null),
        Row(nameof(Confirmed), "expire due", null),
        Row(nameof(Confirmed), "confirm", null),
        Row(nameof(Confirmed), "cancel", nameof(Cancelled)), // C4 Lab 4: staff cancel after the deposit
        Row(nameof(Cancelled), "expire early", null),
        Row(nameof(Cancelled), "expire due", null),
        Row(nameof(Cancelled), "confirm", null),
        Row(nameof(Cancelled), "cancel", null),
    ];

    private static TheoryDataRow<string, string, string?> Row(string state, string action, string? to) =>
        new TheoryDataRow<string, string, string?>(state, action, to).WithTestDisplayName($"{state} → {action} → {to ?? "refused"}");

    [Theory]
    [MemberData(nameof(Table))]
    public void Transition(string state, string action, string? to)
    {
        var reservation = States[state](AReservation()).Build();

        var result = Actions[action](reservation);

        if (to is null)
        {
            Assert.IsType<InvalidTransition>(result.Value);
            Assert.Equal(state, reservation.State.GetType().Name); // a refused transition changes nothing
        }
        else
        {
            Assert.Equal(to, Assert.IsType<Transitioned>(result.Value).To.GetType().Name);
            Assert.Equal(to, reservation.State.GetType().Name);
        }
    }

    [Fact]
    public void Table_covers_every_state_and_action()
    {
        var states = typeof(ReservationState).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(ReservationState))).Select(t => t.Name).ToHashSet();
        var methods = typeof(Reservation).GetMethods().Where(m => m.ReturnType == typeof(TransitionResult)).Select(m => m.Name.ToLowerInvariant()).ToHashSet();
        var rows = Table.Select(r => ((ITheoryDataRow)r).GetData()).Select(d => ((string)d[0]!, (string)d[1]!)).ToHashSet();

        Assert.Equal(states, States.Keys.ToHashSet());
        Assert.Equal(methods, Actions.Keys.Select(a => a.Split(' ')[0]).ToHashSet());
        Assert.All(from s in states from a in Actions.Keys select (s, a), pair => Assert.Contains(pair, rows));
    }
}
