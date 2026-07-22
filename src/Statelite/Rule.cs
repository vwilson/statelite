namespace Statelite;

/// <summary>
/// What a (state, trigger) pair is configured to do — a closed internal union.
/// Rules are evaluated in configuration order; the first whose guard passes wins.
/// The *Async cases need an await to evaluate or execute, so only the async firing
/// path handles them — the sync members throw as soon as resolution reaches one.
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

    /// <summary>Transition to a fixed destination when the awaited guard passes.</summary>
    internal sealed record PermitAsync(TState Destination, Func<CancellationToken, Task<bool>> AsyncGuard)
        : Rule<TState, TTrigger>(Guard: null);

    /// <summary>Transition to a destination awaited from the trigger at fire time,
    /// when the awaited guard (if any) passes.</summary>
    internal sealed record DynamicAsync(
        Func<TTrigger, CancellationToken, Task<TState>> Destination,
        Func<CancellationToken, Task<bool>>? AsyncGuard)
        : Rule<TState, TTrigger>(Guard: null);

    /// <summary>Accept the trigger but do nothing, when the awaited guard passes.</summary>
    internal sealed record IgnoreAsync(Func<CancellationToken, Task<bool>> AsyncGuard)
        : Rule<TState, TTrigger>(Guard: null);

    /// <summary>True when evaluating or executing this rule requires an await.</summary>
    internal bool IsAsync => this is PermitAsync or DynamicAsync or IgnoreAsync;

    /// <summary>Sync cases only; callers must check <see cref="IsAsync"/> first.</summary>
    internal bool Passes => Guard?.Invoke() ?? true;

    internal ValueTask<bool> PassesAsync(CancellationToken cancellationToken) => this switch
    {
        PermitAsync(_, var guard) => new(guard(cancellationToken)),
        IgnoreAsync(var guard) => new(guard(cancellationToken)),
        DynamicAsync(_, var guard) => guard is null ? new(true) : new(guard(cancellationToken)),
        _ => new(Passes),
    };
}
