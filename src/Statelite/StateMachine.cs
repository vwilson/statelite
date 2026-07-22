using System.Diagnostics;

namespace Statelite;

/// <summary>
/// A minimal state machine. States and triggers are any equatable values —
/// enums, records, or strings. Configure with <see cref="Configure"/>, drive with
/// <see cref="Fire"/> or <see cref="FireAsync"/>, and pattern-match the returned
/// <see cref="FireResult{TState, TTrigger}"/>. Not thread-safe; drive each instance
/// from one thread at a time, and await each <see cref="FireAsync"/> before firing again.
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

    /// <summary>Raised after every completed transition, including re-entries — for
    /// <see cref="FireAsync"/>, after every awaited entry action has finished.</summary>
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
    /// Throws <see cref="InvalidOperationException"/> — before any action has run — when the
    /// fire would need an await: rule resolution reaches an async rule, or the transition
    /// involves async entry/exit actions. Use <see cref="FireAsync"/> there.
    /// </summary>
    public FireResult<TState, TTrigger> Fire(TTrigger trigger)
    {
        ThrowIfFiring();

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
                    throw new UnreachableException(); // FindRule throws before returning an async rule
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

    /// <summary>
    /// Like <see cref="Fire"/>, but evaluates async rules and awaits async entry/exit
    /// actions, interleaved with sync ones in registration order. Must be awaited before
    /// the next fire — firing while a previous <see cref="FireAsync"/> is still pending
    /// throws. <paramref name="cancellationToken"/> is observed before anything runs and
    /// flows to every async guard, destination selector, and action registered with a
    /// token-accepting overload.
    /// </summary>
    public async ValueTask<FireResult<TState, TTrigger>> FireAsync(
        TTrigger trigger, CancellationToken cancellationToken = default)
    {
        ThrowIfFiring();
        cancellationToken.ThrowIfCancellationRequested();

        Transition<TState, TTrigger> transition;
        _firing = true;
        try
        {
            switch (await FindRuleAsync(trigger, cancellationToken).ConfigureAwait(false))
            {
                case null:
                    return new FireResult<TState, TTrigger>.Rejected(State, trigger);
                case Rule<TState, TTrigger>.Ignore or Rule<TState, TTrigger>.IgnoreAsync:
                    return new FireResult<TState, TTrigger>.Ignored(State, trigger);
                case Rule<TState, TTrigger>.Permit(var destination, _):
                    transition = new(State, destination, trigger);
                    break;
                case Rule<TState, TTrigger>.PermitAsync(var destination, _):
                    transition = new(State, destination, trigger);
                    break;
                case Rule<TState, TTrigger>.Dynamic(var selector, _):
                    transition = new(State, selector(trigger), trigger);
                    break;
                case Rule<TState, TTrigger>.DynamicAsync(var selector, _):
                    transition = new(
                        State, await selector(trigger, cancellationToken).ConfigureAwait(false), trigger);
                    break;
                default:
                    throw new UnreachableException();
            }

            await ExecuteAsync(transition, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _firing = false;
        }

        Transitioned?.Invoke(transition);
        return new FireResult<TState, TTrigger>.Transitioned(
            transition.Source, transition.Destination, transition.Trigger);
    }

    /// <summary>True when firing <paramref name="trigger"/> now would cause a transition.
    /// Throws when resolution reaches an async rule; use <see cref="CanFireAsync"/> there.
    /// Also guarded against reentrancy like <see cref="Fire"/>: a guard that fires while
    /// this query is resolving would otherwise race a stale rule snapshot against a
    /// machine that already moved.</summary>
    public bool CanFire(TTrigger trigger)
    {
        ThrowIfFiring();
        _firing = true;
        try
        {
            return FindRule(trigger) is Rule<TState, TTrigger>.Permit or Rule<TState, TTrigger>.Dynamic;
        }
        finally
        {
            _firing = false;
        }
    }

    /// <summary>Like <see cref="CanFire"/>, but evaluates async guards — sequentially, in
    /// configuration order, exactly as <see cref="FireAsync"/> would. Same reentrancy
    /// guard as <see cref="FireAsync"/>: a guard that fires while this query awaits
    /// another guard throws instead of corrupting the in-flight resolution.</summary>
    public async ValueTask<bool> CanFireAsync(TTrigger trigger, CancellationToken cancellationToken = default)
    {
        ThrowIfFiring();
        _firing = true;
        try
        {
            return await FindRuleAsync(trigger, cancellationToken).ConfigureAwait(false)
                is Rule<TState, TTrigger>.Permit or Rule<TState, TTrigger>.PermitAsync
                or Rule<TState, TTrigger>.Dynamic or Rule<TState, TTrigger>.DynamicAsync;
        }
        finally
        {
            _firing = false;
        }
    }

    /// <summary>The triggers that would cause a transition from the current state right now
    /// (guards are evaluated; ignored and rejected triggers are excluded). Throws when any
    /// trigger's resolution reaches an async rule, or reentrantly while a guard fires; use
    /// <see cref="GetPermittedTriggersAsync"/> there.</summary>
    public IReadOnlyList<TTrigger> PermittedTriggers
    {
        get
        {
            // Guarded even when the current state has no rules, so the answer is
            // consistent whether or not any per-trigger CanFire call gets to throw.
            ThrowIfFiring();
            return _states.TryGetValue(State, out var configuration)
                ? [.. configuration.Rules.Keys.Where(CanFire)]
                : [];
        }
    }

    /// <summary>Like <see cref="PermittedTriggers"/>, but evaluates async guards.</summary>
    public async ValueTask<IReadOnlyList<TTrigger>> GetPermittedTriggersAsync(
        CancellationToken cancellationToken = default)
    {
        ThrowIfFiring();
        if (!_states.TryGetValue(State, out var configuration))
            return [];

        List<TTrigger> permitted = [];
        foreach (var trigger in configuration.Rules.Keys)
            if (await CanFireAsync(trigger, cancellationToken).ConfigureAwait(false))
                permitted.Add(trigger);
        return permitted;
    }

    private Rule<TState, TTrigger>? FindRule(TTrigger trigger)
    {
        if (!_states.TryGetValue(State, out var configuration)
            || !configuration.Rules.TryGetValue(trigger, out var rules))
            return null;

        foreach (var rule in rules)
        {
            // First-match still applies: an earlier passing sync rule wins without ever
            // reaching an async one; reaching one means the answer needs an await.
            if (rule.IsAsync)
                throw new InvalidOperationException(
                    $"Resolving trigger '{trigger}' in state '{State}' reached an async rule; " +
                    "use FireAsync, CanFireAsync, or GetPermittedTriggersAsync.");
            if (rule.Passes)
                return rule;
        }

        return null;
    }

    private async ValueTask<Rule<TState, TTrigger>?> FindRuleAsync(
        TTrigger trigger, CancellationToken cancellationToken)
    {
        if (!_states.TryGetValue(State, out var configuration)
            || !configuration.Rules.TryGetValue(trigger, out var rules))
            return null;

        // Guards are awaited one at a time, so the first passing rule wins deterministically.
        foreach (var rule in rules)
            if (await rule.PassesAsync(cancellationToken).ConfigureAwait(false))
                return rule;

        return null;
    }

    private void ThrowIfFiring()
    {
        if (_firing)
            throw new InvalidOperationException(
                "A trigger is already being resolved on this machine — a guard, dynamic " +
                "destination, or entry/exit action cannot fire or query, and a pending " +
                "FireAsync must complete before the next fire or query (a Transitioned " +
                "handler may fire, since the transition is finished by then).");
    }

    private void Execute(Transition<TState, TTrigger> transition)
    {
        var source = _states.GetValueOrDefault(transition.Source);
        var destination = _states.GetValueOrDefault(transition.Destination);

        // Fail fast before anything runs: a sync fire must not stop half-way through a
        // transition whose remaining actions can only be awaited.
        if (source?.HasAsyncExitActions is true || destination?.HasAsyncEntryActions is true)
            throw new InvalidOperationException(
                $"Transition '{transition.Source}' -> '{transition.Destination}' involves " +
                "async entry/exit actions; use FireAsync.");

        if (source is not null)
            foreach (var exit in source.ExitActions)
                Run(exit, transition);

        State = transition.Destination;

        if (destination is not null)
            foreach (var entry in destination.EntryActions)
                Run(entry, transition);
    }

    private async ValueTask ExecuteAsync(
        Transition<TState, TTrigger> transition, CancellationToken cancellationToken)
    {
        var source = _states.GetValueOrDefault(transition.Source);
        var destination = _states.GetValueOrDefault(transition.Destination);

        if (source is not null)
            foreach (var exit in source.ExitActions)
                await RunAsync(exit, transition, cancellationToken).ConfigureAwait(false);

        State = transition.Destination;

        if (destination is not null)
            foreach (var entry in destination.EntryActions)
                await RunAsync(entry, transition, cancellationToken).ConfigureAwait(false);
    }

    private static void Run(
        TransitionAction<TState, TTrigger> action, Transition<TState, TTrigger> transition)
    {
        if (action is not TransitionAction<TState, TTrigger>.Sync(var act))
            throw new UnreachableException(); // Execute fails fast on async actions
        act(transition);
    }

    private static async ValueTask RunAsync(
        TransitionAction<TState, TTrigger> action,
        Transition<TState, TTrigger> transition,
        CancellationToken cancellationToken)
    {
        switch (action)
        {
            case TransitionAction<TState, TTrigger>.Sync(var act):
                act(transition);
                break;
            case TransitionAction<TState, TTrigger>.Async(var act):
                await act(transition, cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new UnreachableException();
        }
    }
}
