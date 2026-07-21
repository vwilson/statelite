using System.Diagnostics;

namespace Statelite;

/// <summary>
/// A minimal state machine. States and triggers are any equatable values —
/// enums, records, or strings. Configure with <see cref="Configure"/>, drive with
/// <see cref="Fire"/>, and pattern-match the returned <see cref="FireResult{TState, TTrigger}"/>.
/// Not thread-safe; drive each instance from one thread at a time.
/// </summary>
public sealed class StateMachine<TState, TTrigger>
    where TState : notnull
    where TTrigger : notnull
{
    private readonly Dictionary<TState, StateConfiguration<TState, TTrigger>> _states = [];
    private bool _firing;

    public StateMachine(TState initialState) => State = initialState;

    /// <summary>The state the machine is currently in.</summary>
    public TState State { get; private set; }

    /// <summary>Raised after every completed transition, including re-entries.</summary>
    public event Action<Transition<TState, TTrigger>>? Transitioned;

    /// <summary>Gets (creating if needed) the configuration for <paramref name="state"/>.</summary>
    public StateConfiguration<TState, TTrigger> Configure(TState state)
    {
        if (!_states.TryGetValue(state, out var configuration))
            _states[state] = configuration = new();
        return configuration;
    }

    /// <summary>
    /// Fires <paramref name="trigger"/> against the current state. Never throws for an
    /// unhandled trigger — inspect the returned union (or call
    /// <see cref="FireResult{TState, TTrigger}.EnsureTransitioned"/> when it should be impossible).
    /// </summary>
    public FireResult<TState, TTrigger> Fire(TTrigger trigger)
    {
        if (_firing)
            throw new InvalidOperationException(
                "Fire cannot be called from a guard, dynamic destination, or entry/exit action; " +
                "finish the current transition first (a Transitioned handler may fire).");

        // The guard spans rule resolution too: a guard or dynamic-destination delegate that
        // fired reentrantly could move the machine while the outer trigger is still being
        // resolved against the old state.
        Transition<TState, TTrigger> transition;
        _firing = true;
        try
        {
            switch (FindRule(trigger))
            {
                case null:
                    return new FireResult<TState, TTrigger>.Rejected(State, trigger);
                case Rule<TState, TTrigger>.Ignore:
                    return new FireResult<TState, TTrigger>.Ignored(State, trigger);
                case Rule<TState, TTrigger>.Permit(var destination, _):
                    transition = new(State, destination, trigger);
                    break;
                case Rule<TState, TTrigger>.Dynamic(var destination, _):
                    transition = new(State, destination(trigger), trigger);
                    break;
                default:
                    throw new UnreachableException();
            }

            Execute(transition);
        }
        finally
        {
            _firing = false;
        }

        // Raised after the guard is released: the transition is complete, so a
        // subscriber may chain a follow-up Fire.
        Transitioned?.Invoke(transition);
        return new FireResult<TState, TTrigger>.Transitioned(
            transition.Source, transition.Destination, transition.Trigger);
    }

    /// <summary>True when firing <paramref name="trigger"/> now would cause a transition.</summary>
    public bool CanFire(TTrigger trigger) =>
        FindRule(trigger) is Rule<TState, TTrigger>.Permit or Rule<TState, TTrigger>.Dynamic;

    /// <summary>The triggers that would cause a transition from the current state right now
    /// (guards are evaluated; ignored and rejected triggers are excluded).</summary>
    public IReadOnlyList<TTrigger> PermittedTriggers =>
        _states.TryGetValue(State, out var configuration)
            ? [.. configuration.Rules.Keys.Where(CanFire)]
            : [];

    private Rule<TState, TTrigger>? FindRule(TTrigger trigger) =>
        _states.TryGetValue(State, out var configuration)
            && configuration.Rules.TryGetValue(trigger, out var rules)
            ? rules.FirstOrDefault(static rule => rule.Passes)
            : null;

    private void Execute(Transition<TState, TTrigger> transition)
    {
        if (_states.TryGetValue(transition.Source, out var source))
            foreach (var exit in source.ExitActions)
                exit(transition);

        State = transition.Destination;

        if (_states.TryGetValue(transition.Destination, out var destination))
            foreach (var entry in destination.EntryActions)
                entry(transition);
    }
}
