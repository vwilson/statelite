using System.Diagnostics;

namespace Statelite;

/// <summary>
/// The outcome of <see cref="StateMachine{TState, TTrigger}.Fire"/> — a closed union with
/// exactly three cases: <see cref="Transitioned"/>, <see cref="Ignored"/> and <see cref="Rejected"/>.
/// The private constructor means no other case can exist, so a switch over these three is exhaustive.
/// </summary>
public abstract record FireResult<TState, TTrigger>
    where TState : notnull
    where TTrigger : notnull
{
    private FireResult() { }

    /// <summary>The trigger moved the machine (possibly re-entering the same state).</summary>
    public sealed record Transitioned(TState Source, TState Destination, TTrigger Trigger)
        : FireResult<TState, TTrigger>;

    /// <summary>The current state is configured to ignore the trigger; nothing ran.</summary>
    public sealed record Ignored(TState State, TTrigger Trigger)
        : FireResult<TState, TTrigger>;

    /// <summary>No rule accepted the trigger in the current state — it is unconfigured
    /// there, or every configured guard returned false.</summary>
    public sealed record Rejected(TState State, TTrigger Trigger)
        : FireResult<TState, TTrigger>;

    /// <summary>True when the machine transitioned.</summary>
    public bool Succeeded => this is Transitioned;

    /// <summary>Returns the <see cref="Transitioned"/> case, or throws when the trigger
    /// was ignored or rejected. Use when an unhandled trigger is a programming error.</summary>
    public Transitioned EnsureTransitioned() => this switch
    {
        Transitioned t => t,
        Ignored(var s, var t) => throw new InvalidOperationException(
            $"Trigger '{t}' is ignored in state '{s}'."),
        Rejected(var s, var t) => throw new InvalidOperationException(
            $"Trigger '{t}' is not permitted in state '{s}'."),
        _ => throw new UnreachableException(), // the union is closed; no other case exists
    };
}
