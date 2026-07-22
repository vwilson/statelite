# Statelite

A minimal, pattern-matching-first state machine engine for .NET. Inspired by
[Stateless](https://github.com/dotnet-state-machine/stateless), but deliberately
lighter: ~6 small files, no dependencies, no exceptions for unhandled triggers,
and results you consume with `switch` expressions instead of callbacks.

## Quick start

```csharp
using System.Diagnostics;
using Statelite;
using Result = Statelite.FireResult<Phone, Call>;

var connected = false;

var phone = new StateMachine<Phone, Call>(Phone.OffHook);

phone.Configure(Phone.OffHook)
    .Permit(Call.Dialed, Phone.Ringing)
    .Ignore(Call.HungUp);

phone.Configure(Phone.Ringing)
    .Permit(Call.Answered, Phone.Connected)
    .Permit(Call.HungUp, Phone.OffHook);

phone.Configure(Phone.Connected)
    .OnEntry(t => { connected = true; Console.WriteLine($"connected via {t.Trigger}"); })
    .OnExit(_ => connected = false)
    .PermitIf(Call.PutOnHold, Phone.OnHold, () => connected)
    .Permit(Call.HungUp, Phone.OffHook);

// Fire never throws for an unhandled trigger — it returns a closed union.
var message = phone.Fire(Call.Dialed) switch
{
    Result.Transitioned(var from, var to, _) => $"{from} -> {to}",
    Result.Ignored(var state, var trigger)   => $"{trigger} ignored in {state}",
    Result.Rejected(var state, var trigger)  => $"{trigger} not allowed in {state}",
    _ => throw new UnreachableException(), // silences CS8509; see below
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

## Async support

Entry/exit actions, guards, and dynamic destinations all have awaited
counterparts, driven by `FireAsync`:

```csharp
door.Configure(DoorState.Open)
    .OnEntryAsync((t, ct) => repo.SaveAsync(t.Destination, ct))
    .PermitIfAsync(Cmd.Lock, DoorState.Locked, () => keys.AvailableAsync());

var result = await door.FireAsync(Cmd.Lock, cancellationToken);  // same FireResult union
```

- `FireAsync` returns `ValueTask<FireResult<...>>` — the same closed union as
  `Fire`. Async changes how a transition *runs*, not the outcome model.
- Sync and async actions live in one list and run in registration order; each
  async action is awaited before the next action starts.
- Rules stay first-match, and async guards are awaited sequentially in
  configuration order — so a guarded async `Ignore` still falls through to a
  `Permit` deterministically.
- The `CancellationToken` given to `FireAsync` flows to every async guard,
  destination selector, and action registered with a token-accepting overload.
  Cancellation surfaces as `OperationCanceledException`; if it happens
  mid-transition the machine stays wherever the completed actions left it
  (still the source state during exits, the destination during entries).
  An action that *throws* behaves the same way: the exception propagates,
  the machine stays where the completed actions left it, and it remains
  usable for the next fire.
- `Transitioned` is raised only after every awaited entry action has completed.
- A `FireAsync` must be awaited before the next fire — any fire that overlaps a
  pending one throws, and firing from inside an async guard, selector, or
  action throws too: the reentrancy guard covers the whole awaited execution.
- The reentrancy guard covers queries as well as fires: `CanFire`, `CanFireAsync`,
  `PermittedTriggers`, and `GetPermittedTriggersAsync` all throw if a guard fires
  reentrantly while they're resolving, rather than answering against a stale rule
  snapshot from before the machine moved.

### What the sync members do on async configurations

Every sync member is explicit — it throws `InvalidOperationException` rather
than blocking or silently skipping:

| Member | Behavior with async configuration |
|---|---|
| `Fire` | Throws when rule resolution reaches an async rule, or when the transition's source/destination has async exit/entry actions — before any action has run. |
| `CanFire` / `PermittedTriggers` | Throw when resolution reaches an async rule; use `CanFireAsync` / `GetPermittedTriggersAsync`. |

All four also throw if called while another fire or query is already resolving on the
same machine — the same reentrancy rule `Fire`/`FireAsync` apply to themselves, extended
to queries so a guard can't reentrantly fire out from under one that's mid-resolution.

"Reaches" preserves first-match: when an earlier sync rule already passes, the
sync members still answer even with async rules configured behind it.

## API surface

That's the whole thing:

| Member | Purpose |
|---|---|
| `new StateMachine<TState, TTrigger>(initial)` | Create a machine in `initial`. |
| `Configure(state)` | Fluent per-state configuration (below). |
| `Fire(trigger)` | Fire a trigger; returns the `FireResult` union. |
| `FireAsync(trigger, ct)` | Awaited fire; evaluates async rules and awaits async actions. Same union. |
| `CanFire(trigger)` / `PermittedTriggers` | Would firing transition right now? Guards are evaluated. |
| `CanFireAsync(trigger, ct)` / `GetPermittedTriggersAsync(ct)` | Async counterparts; async guards awaited sequentially. |
| `State` | Current state. |
| `Transitioned` (event) | Raised after every completed transition (after awaited entry actions). |

Per state, via `Configure`:

| Member | Purpose |
|---|---|
| `Permit(trigger, destination)` | Transition; permitting the same state re-enters it (exit + entry run). |
| `PermitIf(trigger, destination, guard)` | Transition only when the guard passes. |
| `PermitIfAsync(trigger, destination, guard)` | Awaited guard; only the async members evaluate it. |
| `PermitDynamic(trigger, t => destination)` / `PermitDynamicIf` | Destination computed at fire time. |
| `PermitDynamicAsync(trigger, t => destination)` / `PermitDynamicIfAsync` | Destination awaited at fire time. |
| `Ignore(trigger)` / `IgnoreIf(trigger, guard)` | Accept the trigger, do nothing. |
| `IgnoreIfAsync(trigger, guard)` | Accept and do nothing when the awaited guard passes. |
| `OnEntry(action)` / `OnExit(action)` | Actions receive the `Transition` (source, destination, trigger). |
| `OnEntryAsync(action)` / `OnExitAsync(action)` | Awaited actions; only `FireAsync` runs them. |

Every `*Async` configuration method has an overload whose delegate also receives the
firing `CancellationToken`.

Rules for the same trigger are evaluated in configuration order; the first whose guard
passes wins — so a guarded `Ignore` can fall through to a `Permit`. Order of a
transition: source `OnExit` → state change → destination `OnEntry` → `Transitioned`
event (identical for `FireAsync`, with the async steps awaited along the way).
Call `EnsureTransitioned()` on a result when an unhandled trigger is a programming error
and you *want* an exception.

## What was left out (on purpose)

Compared to Stateless: no hierarchical states/substates, no
parameterized-trigger classes (put data in your trigger records and pattern-match it,
or use `PermitDynamic`), no export-to-DOT, no internal transitions, no reentrant
queueing (firing from inside a guard, dynamic destination, or entry/exit action throws
instead — a `Transitioned` event handler *may* fire, since the transition is complete
by then). Machines are not thread-safe; drive each instance from one thread at a time,
and await each `FireAsync` before the next fire. Reconfiguring a machine (calling
`Configure` to add rules or actions) while a fire is in flight is likewise
unsupported — build the whole configuration up front.

## Building

Projects target `net11.0` with `<LangVersion>preview</LangVersion>`. Because the
.NET 11 SDK is still in preview, the shared `Directory.Build.props` carries a
one-line fallback that targets `net10.0` when built with the current stable SDK —
so `dotnet build` and `dotnet test` work on either. The fallback is meant to be
deleted once .NET 11 ships.

```sh
dotnet test                                       # 48 tests
dotnet run --project samples/Statelite.Sample     # demo
```

## License

[MIT](LICENSE).
