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
    // An awaited entry action — e.g. persisting the new state. Only FireAsync can
    // run it; a sync Fire into Connected would throw before anything ran.
    .OnEntryAsync(async (t, ct) =>
    {
        await Task.Delay(50, ct); // stands in for a real save
        connected = true;
        Console.WriteLine($"  (state {t.Destination} persisted)");
    })
    .OnExit(_ => connected = false)
    // An awaited guard — evaluated only by the async members, in configuration order.
    .PermitIfAsync(Call.PutOnHold, Phone.OnHold, async () => { await Task.Yield(); return connected; })
    .Permit(Call.HungUp, Phone.OffHook);

phone.Configure(Phone.OnHold)
    .Permit(Call.Resumed, Phone.Connected)
    .Permit(Call.HungUp, Phone.OffHook);

// Raised after every completed transition — for FireAsync, only after every awaited
// entry action has finished, so "persisted" always prints before this line.
phone.Transitioned += t => Console.WriteLine($"  [{t.Source} --{t.Trigger}--> {t.Destination}]");

foreach (var call in new[] { Call.Answered, Call.Dialed, Call.Answered, Call.PutOnHold, Call.Resumed, Call.HungUp })
{
    // FireAsync returns the same closed union as Fire — match its three cases exhaustively.
    var result = await phone.FireAsync(call);
    var message = result switch
    {
        Result.Transitioned(_, var to, _) => $"now {to}",
        Result.Ignored(var state, var trigger) => $"{trigger} ignored while {state}",
        Result.Rejected(var state, var trigger) => $"{trigger} not allowed while {state}",
        _ => throw new System.Diagnostics.UnreachableException(),
    };
    Console.WriteLine($"{call,-9} => {message}");
}

Console.WriteLine(
    $"Final state: {phone.State}, permitted now: [{string.Join(", ", await phone.GetPermittedTriggersAsync())}]");

enum Phone { OffHook, Ringing, Connected, OnHold }

enum Call { Dialed, Answered, HungUp, PutOnHold, Resumed }
