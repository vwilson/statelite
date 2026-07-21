namespace Statelite;

/// <summary>A single movement of the machine from <paramref name="Source"/> to
/// <paramref name="Destination"/>, caused by <paramref name="Trigger"/>.</summary>
public sealed record Transition<TState, TTrigger>(TState Source, TState Destination, TTrigger Trigger)
    where TState : notnull
    where TTrigger : notnull
{
    /// <summary>True when the machine re-entered the state it was already in.</summary>
    public bool IsReentry => EqualityComparer<TState>.Default.Equals(Source, Destination);
}
