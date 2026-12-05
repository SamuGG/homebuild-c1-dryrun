namespace HomeBuild.Domain;

/// <summary>A reservation's state. Closed: only this assembly can add a state, so switches over it are exhaustive.</summary>
public closed record class ReservationState
{
    public TransitionResult Expire(DateTimeOffset now) => this switch
    {
        Held held when now >= held.ExpiresAt => new Transitioned(new Expired(now)),
        Held held => new InvalidTransition(held, $"The hold runs until {held.ExpiresAt:O}."),
        Expired or Confirmed or Cancelled => new InvalidTransition(this, "Only a held reservation can expire."),
    };

    public TransitionResult Cancel(DateTimeOffset now) => this switch
    {
        // C4 Lab 4: staff may cancel a confirmed reservation; the API keeps buyers to Held.
        Held or Confirmed => new Transitioned(new Cancelled(now)),
        Expired or Cancelled => new InvalidTransition(this, "Only a held or confirmed reservation can be cancelled."),
    };

    public TransitionResult Confirm(DateTimeOffset depositPaidAt) => this switch
    {
        Held => new Transitioned(new Confirmed(depositPaidAt)),
        Expired or Confirmed or Cancelled => new InvalidTransition(this, "Only a held reservation can be confirmed."),
    };

    /// <summary>
    /// C8 Lab 5: a deposit paid after the hold ran out. Allowed only from Expired; the caller must re-hold the unit first
    /// (<see cref="Unit.Rehold"/>), because an expired reservation no longer holds it.
    /// </summary>
    public TransitionResult ConfirmLate(DateTimeOffset depositPaidAt) => this switch
    {
        Expired => new Transitioned(new Confirmed(depositPaidAt)),
        Held or Confirmed or Cancelled => new InvalidTransition(this, "Only an expired reservation can be confirmed late."),
    };
}

public sealed record Held(DateTimeOffset ExpiresAt) : ReservationState;

public sealed record Expired(DateTimeOffset At) : ReservationState;

public sealed record Confirmed(DateTimeOffset DepositPaidAt) : ReservationState;

public sealed record Cancelled(DateTimeOffset At) : ReservationState;

public sealed record Transitioned(ReservationState To);

public sealed record InvalidTransition(ReservationState From, string Reason);

public union TransitionResult(Transitioned, InvalidTransition);
