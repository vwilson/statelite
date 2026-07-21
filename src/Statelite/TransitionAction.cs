namespace Statelite;

/// <summary>
/// A single entry or exit action — a closed internal union with one case per calling
/// convention, so sync and async actions can share one ordered list and run in
/// registration order.
/// </summary>
internal abstract record TransitionAction<TState, TTrigger>
    where TState : notnull
    where TTrigger : notnull
{
    /// <summary>A synchronous action; both firing paths can run it.</summary>
    internal sealed record Sync(Action<Transition<TState, TTrigger>> Action)
        : TransitionAction<TState, TTrigger>;

    /// <summary>An awaited action; only
    /// <see cref="StateMachine{TState, TTrigger}.FireAsync"/> can run it.</summary>
    internal sealed record Async(Func<Transition<TState, TTrigger>, CancellationToken, Task> Action)
        : TransitionAction<TState, TTrigger>;
}
