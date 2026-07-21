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
    .OnEntry(_ => connected = true)
    .OnExit(_ => connected = false)
    .PermitIf(Call.PutOnHold, Phone.OnHold, () => connected)
    .Permit(Call.HungUp, Phone.OffHook);

phone.Configure(Phone.OnHold)
    .Permit(Call.Resumed, Phone.Connected)
    .Permit(Call.HungUp, Phone.OffHook);

phone.Transitioned += t => Console.WriteLine($"  [{t.Source} --{t.Trigger}--> {t.Destination}]");

foreach (var call in new[] { Call.Answered, Call.Dialed, Call.Answered, Call.PutOnHold, Call.Resumed, Call.HungUp })
{
    // The result is a closed union — match its three cases exhaustively.
    var message = phone.Fire(call) switch
    {
        Result.Transitioned(_, var to, _) => $"now {to}",
        Result.Ignored(var state, var trigger) => $"{trigger} ignored while {state}",
        Result.Rejected(var state, var trigger) => $"{trigger} not allowed while {state}",
        _ => throw new System.Diagnostics.UnreachableException(),
    };
    Console.WriteLine($"{call,-9} => {message}");
}

Console.WriteLine($"Final state: {phone.State}, permitted now: [{string.Join(", ", phone.PermittedTriggers)}]");

enum Phone { OffHook, Ringing, Connected, OnHold }

enum Call { Dialed, Answered, HungUp, PutOnHold, Resumed }
