# Statelite

A minimal, pattern-matching-first state machine engine for .NET. Inspired by
[Stateless](https://github.com/dotnet-state-machine/stateless), but deliberately
lighter: ~5 small files, no dependencies, no exceptions for unhandled triggers,
and results you consume with `switch` expressions instead of callbacks.

## Quick start

```csharp
using Statelite;
using Result = Statelite.FireResult<Phone, Call>;

var phone = new StateMachine<Phone, Call>(Phone.OffHook);

phone.Configure(Phone.OffHook)
    .Permit(Call.Dialed, Phone.Ringing)
    .Ignore(Call.HungUp);

phone.Configure(Phone.Connected)
    .OnEntry(t => Console.WriteLine($"connected via {t.Trigger}"))
    .PermitIf(Call.PutOnHold, Phone.OnHold, () => connected)
    .Permit(Call.HungUp, Phone.OffHook);

// Fire never throws for an unhandled trigger — it returns a closed union.
var message = phone.Fire(Call.Dialed) switch
{
    Result.Transitioned(var from, var to, _) => $"{from} -> {to}",
    Result.Ignored(var state, var trigger)   => $"{trigger} ignored in {state}",
    Result.Rejected(var state, var trigger)  => $"{trigger} not allowed in {state}",
};
```

Run the full example with `dotnet run --project samples/Statelite.Sample`.

## The union design

`Fire` returns `FireResult<TState, TTrigger>`, a *closed union* with exactly three
cases — `Transitioned`, `Ignored`, `Rejected` — encoded as a sealed record hierarchy
with a private constructor, so no fourth case can ever exist. This is the same shape
C#'s upcoming native union types lower to; once `union` declarations ship in a stable
compiler, `FireResult` (and the internal `Rule` union) can be rewritten as one with no
change to consuming code. Until the compiler can prove closedness, switches need a
final `_ => throw new UnreachableException()` arm to silence CS8509.

States and triggers are ordinary equatable values — enums, records, or strings.
Because records compare by value, a record union works as the state type too:

```csharp
abstract record Conn
{
    sealed record Idle : Conn;
    sealed record Connected(string Host) : Conn;
}

var machine = new StateMachine<Conn, Net>(new Conn.Idle());
machine.Configure(new Conn.Idle()).Permit(Net.Connect, new Conn.Connected("srv1"));

var host = machine.State switch { Conn.Connected(var h) => h, _ => "none" };
```

## API surface

That's the whole thing:

| Member | Purpose |
|---|---|
| `new StateMachine<TState, TTrigger>(initial)` | Create a machine in `initial`. |
| `Configure(state)` | Fluent per-state configuration (below). |
| `Fire(trigger)` | Fire a trigger; returns the `FireResult` union. |
| `CanFire(trigger)` / `PermittedTriggers` | Would firing transition right now? Guards are evaluated. |
| `State` | Current state. |
| `Transitioned` (event) | Raised after every completed transition. |

Per state, via `Configure`:

| Member | Purpose |
|---|---|
| `Permit(trigger, destination)` | Transition; permitting the same state re-enters it (exit + entry run). |
| `PermitIf(trigger, destination, guard)` | Transition only when the guard passes. |
| `PermitDynamic(trigger, t => destination)` / `PermitDynamicIf` | Destination computed at fire time. |
| `Ignore(trigger)` / `IgnoreIf(trigger, guard)` | Accept the trigger, do nothing. |
| `OnEntry(action)` / `OnExit(action)` | Actions receive the `Transition` (source, destination, trigger). |

Rules for the same trigger are evaluated in configuration order; the first whose guard
passes wins — so a guarded `Ignore` can fall through to a `Permit`. Order of a
transition: source `OnExit` → state change → destination `OnEntry` → `Transitioned` event.
Call `EnsureTransitioned()` on a result when an unhandled trigger is a programming error
and you *want* an exception.

## What was left out (on purpose)

Compared to Stateless: no hierarchical states/substates, no async actions, no
parameterized-trigger classes (put data in your trigger records and pattern-match it,
or use `PermitDynamic`), no export-to-DOT, no internal transitions, no reentrant
queueing (firing from inside a guard, dynamic destination, or entry/exit action throws
instead — a `Transitioned` event handler *may* fire, since the transition is complete
by then). Machines are not thread-safe; drive each instance from one thread at a time.

## Building

Projects target `net11.0` with `<LangVersion>preview</LangVersion>`. Because the
.NET 11 SDK is still in preview, each `.csproj` carries a one-line fallback that
targets `net10.0` when built with the current stable SDK — so `dotnet build` and
`dotnet test` work on either. The fallback is meant to be deleted once .NET 11 ships.

```sh
dotnet test                                       # 18 tests
dotnet run --project samples/Statelite.Sample     # demo
```
