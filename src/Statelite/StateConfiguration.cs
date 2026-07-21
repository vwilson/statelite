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
    internal List<Action<Transition<TState, TTrigger>>> EntryActions { get; } = [];
    internal List<Action<Transition<TState, TTrigger>>> ExitActions { get; } = [];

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

    /// <summary>Run <paramref name="action"/> after the machine enters this state.</summary>
    public StateConfiguration<TState, TTrigger> OnEntry(Action<Transition<TState, TTrigger>> action)
    {
        EntryActions.Add(action);
        return this;
    }

    /// <summary>Run <paramref name="action"/> before the machine leaves this state.</summary>
    public StateConfiguration<TState, TTrigger> OnExit(Action<Transition<TState, TTrigger>> action)
    {
        ExitActions.Add(action);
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
