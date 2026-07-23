# Statelite samples

The sample project contains three focused scenarios:

| Sample | What it demonstrates |
|---|---|
| `basic` | Configuration, firing triggers, all three `FireResult` cases, and permitted-trigger queries |
| `rules` | Ordered guards, first-match behavior, and falling through to later rules |
| `async` | Awaited guards and entry actions, cancellation-token flow, async queries, and transition events |

Run all three:

```sh
dotnet run --project samples/Statelite.Sample
```

Run one by name:

```sh
dotnet run --project samples/Statelite.Sample -- basic
dotnet run --project samples/Statelite.Sample -- rules
dotnet run --project samples/Statelite.Sample -- async
```

Each scenario is kept in its own source file so it can be read independently:

- [`BasicSample.cs`](Statelite.Sample/BasicSample.cs)
- [`OrderedRulesSample.cs`](Statelite.Sample/OrderedRulesSample.cs)
- [`AsyncSample.cs`](Statelite.Sample/AsyncSample.cs)
