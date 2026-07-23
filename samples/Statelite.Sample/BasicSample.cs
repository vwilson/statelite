using System.Diagnostics;

namespace Statelite.Sample;

internal static class BasicSample
{
    public static void Run()
    {
        var gate = new StateMachine<GateState, GateTrigger>(GateState.Locked);

        gate.Configure(GateState.Locked)
            .Permit(GateTrigger.Coin, GateState.Unlocked);

        gate.Configure(GateState.Unlocked)
            .Ignore(GateTrigger.Coin)
            .Permit(GateTrigger.Pass, GateState.Locked);

        foreach (var trigger in new[]
                 {
                     GateTrigger.Pass,
                     GateTrigger.Coin,
                     GateTrigger.Coin,
                     GateTrigger.Pass,
                 })
        {
            var message = gate.Fire(trigger) switch
            {
                FireResult<GateState, GateTrigger>.Transitioned(var from, var to, _) =>
                    $"transitioned {from} -> {to}",
                FireResult<GateState, GateTrigger>.Ignored(var state, _) =>
                    $"ignored in {state}",
                FireResult<GateState, GateTrigger>.Rejected(var state, _) =>
                    $"rejected in {state}",
                _ => throw new UnreachableException(),
            };

            Console.WriteLine($"{trigger,-4}: {message}");
        }

        Console.WriteLine(
            $"Permitted while {gate.State}: [{string.Join(", ", gate.PermittedTriggers)}]");
    }
}

internal enum GateState
{
    Locked,
    Unlocked,
}

internal enum GateTrigger
{
    Coin,
    Pass,
}
