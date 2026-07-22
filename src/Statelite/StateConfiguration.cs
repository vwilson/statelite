namespace Statelite;

/// <summary>
/// Fluent configuration for a single state, obtained from
/// <see cref="StateMachine{TState, TTrigger}.Configure"/>.
/// </summary>
public sealed class StateConfiguration<TState, TTrigger>
    where TState : notnull
    where TTrigger : notnull
{
    internal Dictionary<TTrigger, List<Rule<TState, TTrigger>>> Rules { get; } = [];
    internal List<TransitionAction<TState, TTrigger>> EntryActions { get; } = [];
    internal List<TransitionAction<TState, TTrigger>> ExitActions { get; } = [];

    /// <summary>True when any entry action must be awaited; the sync Fire fails fast then.</summary>
    internal bool HasAsyncEntryActions { get; private set; }

    /// <summary>True when any exit action must be awaited; the sync Fire fails fast then.</summary>
    internal bool HasAsyncExitActions { get; private set; }

    internal StateConfiguration() { }

    /// <summary>When <paramref name="trigger"/> fires, transition to <paramref name="destination"/>.
    /// Permitting the current state again causes a re-entry (exit and entry actions run).</summary>
    public StateConfiguration<TState, TTrigger> Permit(TTrigger trigger, TState destination) =>
        Add(trigger, new Rule<TState, TTrigger>.Permit(destination, Guard: null));

    /// <summary>Like <see cref="Permit"/>, but only when <paramref name="guard"/> returns true.</summary>
    public StateConfiguration<TState, TTrigger> PermitIf(TTrigger trigger, TState destination, Func<bool> guard) =>
        Add(trigger, new Rule<TState, TTrigger>.Permit(destination, guard));

    /// <summary>When <paramref name="trigger"/> fires, transition to the state
    /// <paramref name="destination"/> computes from the trigger at fire time.</summary>
    public StateConfiguration<TState, TTrigger> PermitDynamic(TTrigger trigger, Func<TTrigger, TState> destination) =>
        Add(trigger, new Rule<TState, TTrigger>.Dynamic(destination, Guard: null));

    /// <summary>Like <see cref="PermitDynamic"/>, but only when <paramref name="guard"/> returns true.</summary>
    public StateConfiguration<TState, TTrigger> PermitDynamicIf(TTrigger trigger, Func<TTrigger, TState> destination, Func<bool> guard) =>
        Add(trigger, new Rule<TState, TTrigger>.Dynamic(destination, guard));

    /// <summary>Accept <paramref name="trigger"/> in this state without transitioning.</summary>
    public StateConfiguration<TState, TTrigger> Ignore(TTrigger trigger) =>
        Add(trigger, new Rule<TState, TTrigger>.Ignore(Guard: null));

    /// <summary>Like <see cref="Ignore"/>, but only when <paramref name="guard"/> returns true.</summary>
    public StateConfiguration<TState, TTrigger> IgnoreIf(TTrigger trigger, Func<bool> guard) =>
        Add(trigger, new Rule<TState, TTrigger>.Ignore(guard));

    /// <summary>Like <see cref="PermitIf"/>, but the guard is awaited. Only the async
    /// members (<see cref="StateMachine{TState, TTrigger}.FireAsync"/> and friends) can
    /// evaluate this rule — the sync ones throw when resolution reaches it.</summary>
    public StateConfiguration<TState, TTrigger> PermitIfAsync(TTrigger trigger, TState destination, Func<Task<bool>> guard) =>
        PermitIfAsync(trigger, destination, _ => guard());

    /// <summary>Same as the other PermitIfAsync overload, with the firing
    /// <see cref="CancellationToken"/> passed to the guard.</summary>
    public StateConfiguration<TState, TTrigger> PermitIfAsync(TTrigger trigger, TState destination, Func<CancellationToken, Task<bool>> guard) =>
        Add(trigger, new Rule<TState, TTrigger>.PermitAsync(destination, guard));

    /// <summary>Like <see cref="PermitDynamic"/>, but the destination is awaited. Only the
    /// async members (<see cref="StateMachine{TState, TTrigger}.FireAsync"/> and friends)
    /// can evaluate this rule — the sync ones throw when resolution reaches it.</summary>
    public StateConfiguration<TState, TTrigger> PermitDynamicAsync(TTrigger trigger, Func<TTrigger, Task<TState>> destination) =>
        PermitDynamicAsync(trigger, (trig, _) => destination(trig));

    /// <summary>Same as the other PermitDynamicAsync overload, with the firing
    /// <see cref="CancellationToken"/> passed to the selector.</summary>
    public StateConfiguration<TState, TTrigger> PermitDynamicAsync(TTrigger trigger, Func<TTrigger, CancellationToken, Task<TState>> destination) =>
        Add(trigger, new Rule<TState, TTrigger>.DynamicAsync(destination, AsyncGuard: null));

    /// <summary>Like <see cref="PermitDynamicAsync(TTrigger, Func{TTrigger, Task{TState}})"/>,
    /// but only when the awaited <paramref name="guard"/> passes — so it can fall through
    /// to a later rule, matching <see cref="PermitDynamicIf"/> on the sync side.</summary>
    public StateConfiguration<TState, TTrigger> PermitDynamicIfAsync(TTrigger trigger, Func<TTrigger, Task<TState>> destination, Func<Task<bool>> guard) =>
        PermitDynamicIfAsync(trigger, (trig, _) => destination(trig), _ => guard());

    /// <summary>Same as the other PermitDynamicIfAsync overload, with the firing
    /// <see cref="CancellationToken"/> passed to the selector and the guard.</summary>
    public StateConfiguration<TState, TTrigger> PermitDynamicIfAsync(TTrigger trigger, Func<TTrigger, CancellationToken, Task<TState>> destination, Func<CancellationToken, Task<bool>> guard) =>
        Add(trigger, new Rule<TState, TTrigger>.DynamicAsync(destination, guard));

    /// <summary>Like <see cref="IgnoreIf"/>, but the guard is awaited. Only the async
    /// members (<see cref="StateMachine{TState, TTrigger}.FireAsync"/> and friends) can
    /// evaluate this rule — the sync ones throw when resolution reaches it.</summary>
    public StateConfiguration<TState, TTrigger> IgnoreIfAsync(TTrigger trigger, Func<Task<bool>> guard) =>
        IgnoreIfAsync(trigger, _ => guard());

    /// <summary>Same as the other IgnoreIfAsync overload, with the firing
    /// <see cref="CancellationToken"/> passed to the guard.</summary>
    public StateConfiguration<TState, TTrigger> IgnoreIfAsync(TTrigger trigger, Func<CancellationToken, Task<bool>> guard) =>
        Add(trigger, new Rule<TState, TTrigger>.IgnoreAsync(guard));

    /// <summary>Run <paramref name="action"/> after the machine enters this state.</summary>
    public StateConfiguration<TState, TTrigger> OnEntry(Action<Transition<TState, TTrigger>> action)
    {
        EntryActions.Add(new TransitionAction<TState, TTrigger>.Sync(action));
        return this;
    }

    /// <summary>Await <paramref name="action"/> after the machine enters this state.
    /// Only <see cref="StateMachine{TState, TTrigger}.FireAsync"/> can run it — the sync
    /// <see cref="StateMachine{TState, TTrigger}.Fire"/> throws instead of blocking.</summary>
    public StateConfiguration<TState, TTrigger> OnEntryAsync(Func<Transition<TState, TTrigger>, Task> action) =>
        OnEntryAsync((transition, _) => action(transition));

    /// <summary>Same as the other OnEntryAsync overload, with the firing
    /// <see cref="CancellationToken"/> passed to the action.</summary>
    public StateConfiguration<TState, TTrigger> OnEntryAsync(Func<Transition<TState, TTrigger>, CancellationToken, Task> action)
    {
        EntryActions.Add(new TransitionAction<TState, TTrigger>.Async(action));
        HasAsyncEntryActions = true;
        return this;
    }

    /// <summary>Run <paramref name="action"/> before the machine leaves this state.</summary>
    public StateConfiguration<TState, TTrigger> OnExit(Action<Transition<TState, TTrigger>> action)
    {
        ExitActions.Add(new TransitionAction<TState, TTrigger>.Sync(action));
        return this;
    }

    /// <summary>Await <paramref name="action"/> before the machine leaves this state.
    /// Only <see cref="StateMachine{TState, TTrigger}.FireAsync"/> can run it — the sync
    /// <see cref="StateMachine{TState, TTrigger}.Fire"/> throws instead of blocking.</summary>
    public StateConfiguration<TState, TTrigger> OnExitAsync(Func<Transition<TState, TTrigger>, Task> action) =>
        OnExitAsync((transition, _) => action(transition));

    /// <summary>Same as the other OnExitAsync overload, with the firing
    /// <see cref="CancellationToken"/> passed to the action.</summary>
    public StateConfiguration<TState, TTrigger> OnExitAsync(Func<Transition<TState, TTrigger>, CancellationToken, Task> action)
    {
        ExitActions.Add(new TransitionAction<TState, TTrigger>.Async(action));
        HasAsyncExitActions = true;
        return this;
    }

    private StateConfiguration<TState, TTrigger> Add(TTrigger trigger, Rule<TState, TTrigger> rule)
    {
        if (!Rules.TryGetValue(trigger, out var rules))
            Rules[trigger] = rules = [];
        rules.Add(rule);
        return this;
    }
}
