namespace Statelite;

/// <summary>
/// What a (state, trigger) pair is configured to do — a closed internal union.
/// Rules are evaluated in configuration order; the first whose guard passes wins.
/// </summary>
internal abstract record Rule<TState, TTrigger>(Func<bool>? Guard)
    where TState : notnull
    where TTrigger : notnull
{
    /// <summary>Transition to a fixed destination state.</summary>
    internal sealed record Permit(TState Destination, Func<bool>? Guard)
        : Rule<TState, TTrigger>(Guard);

    /// <summary>Transition to a destination computed from the trigger at fire time.</summary>
    internal sealed record Dynamic(Func<TTrigger, TState> Destination, Func<bool>? Guard)
        : Rule<TState, TTrigger>(Guard);

    /// <summary>Accept the trigger but do nothing — no exit/entry actions run.</summary>
    internal sealed record Ignore(Func<bool>? Guard)
        : Rule<TState, TTrigger>(Guard);

    internal bool Passes => Guard?.Invoke() ?? true;
}
