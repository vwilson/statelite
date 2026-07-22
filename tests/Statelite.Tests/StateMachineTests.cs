using Statelite;
using Result = Statelite.FireResult<Statelite.Tests.Door, Statelite.Tests.Cmd>;

namespace Statelite.Tests;

public enum Door { Closed, Open, Locked }

public enum Cmd { OpenIt, CloseIt, Lock, Unlock, Knock }

public class StateMachineTests
{
    private static StateMachine<Door, Cmd> CreateDoor(bool hasKey = true)
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);

        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .PermitIf(Cmd.Lock, Door.Locked, () => hasKey)
            .Ignore(Cmd.CloseIt);

        machine.Configure(Door.Open)
            .Permit(Cmd.CloseIt, Door.Closed);

        machine.Configure(Door.Locked)
            .PermitIf(Cmd.Unlock, Door.Closed, () => hasKey);

        return machine;
    }

    [Fact]
    public void Starts_in_initial_state()
    {
        Assert.Equal(Door.Closed, CreateDoor().State);
    }

    [Fact]
    public void Permitted_trigger_transitions_and_reports_it()
    {
        var machine = CreateDoor();

        var result = machine.Fire(Cmd.OpenIt);

        Assert.Equal(new Result.Transitioned(Door.Closed, Door.Open, Cmd.OpenIt), result);
        Assert.Equal(Door.Open, machine.State);
        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Unconfigured_trigger_is_rejected_and_state_is_unchanged()
    {
        var machine = CreateDoor();

        var result = machine.Fire(Cmd.Knock);

        Assert.Equal(new Result.Rejected(Door.Closed, Cmd.Knock), result);
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public void Trigger_in_state_with_no_configuration_is_rejected()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Open);

        Assert.Equal(new Result.Rejected(Door.Open, Cmd.Knock), machine.Fire(Cmd.Knock));
    }

    [Fact]
    public void Ignored_trigger_reports_ignored_and_runs_no_actions()
    {
        var machine = CreateDoor();
        var log = new List<string>();
        machine.Configure(Door.Closed).OnEntry(_ => log.Add("entry")).OnExit(_ => log.Add("exit"));

        var result = machine.Fire(Cmd.CloseIt);

        Assert.Equal(new Result.Ignored(Door.Closed, Cmd.CloseIt), result);
        Assert.Equal(Door.Closed, machine.State);
        Assert.Empty(log);
    }

    [Fact]
    public void Failed_guard_rejects_the_trigger()
    {
        var machine = CreateDoor(hasKey: false);

        Assert.Equal(new Result.Rejected(Door.Closed, Cmd.Lock), machine.Fire(Cmd.Lock));
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public void First_rule_whose_guard_passes_wins()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIf(Cmd.OpenIt, Door.Locked, () => false)
            .PermitIf(Cmd.OpenIt, Door.Open, () => true)
            .Permit(Cmd.OpenIt, Door.Closed); // never reached

        machine.Fire(Cmd.OpenIt);

        Assert.Equal(Door.Open, machine.State);
    }

    [Fact]
    public void Guarded_ignore_falls_through_to_permit()
    {
        var muted = true;
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .IgnoreIf(Cmd.OpenIt, () => muted)
            .Permit(Cmd.OpenIt, Door.Open);

        Assert.IsType<Result.Ignored>(machine.Fire(Cmd.OpenIt));

        muted = false;
        Assert.IsType<Result.Transitioned>(machine.Fire(Cmd.OpenIt));
        Assert.Equal(Door.Open, machine.State);
    }

    [Fact]
    public void Exit_then_entry_actions_run_in_order_with_the_transition()
    {
        var machine = CreateDoor();
        var log = new List<string>();
        machine.Configure(Door.Closed).OnExit(t => log.Add($"exit {t.Source}->{t.Destination}"));
        machine.Configure(Door.Open).OnEntry(t => log.Add($"enter {t.Source}->{t.Destination} by {t.Trigger}"));
        machine.Transitioned += t => log.Add($"event {t.Destination}");

        machine.Fire(Cmd.OpenIt);

        Assert.Equal(["exit Closed->Open", "enter Closed->Open by OpenIt", "event Open"], log);
    }

    [Fact]
    public void Permitting_the_same_state_causes_reentry()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        var log = new List<string>();
        machine.Configure(Door.Closed)
            .Permit(Cmd.Knock, Door.Closed)
            .OnEntry(t => log.Add($"enter reentry={t.IsReentry}"))
            .OnExit(_ => log.Add("exit"));

        var result = machine.Fire(Cmd.Knock);

        Assert.Equal(new Result.Transitioned(Door.Closed, Door.Closed, Cmd.Knock), result);
        Assert.Equal(["exit", "enter reentry=True"], log);
    }

    [Fact]
    public void Dynamic_destination_is_computed_from_the_trigger()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitDynamic(Cmd.OpenIt, trigger => trigger is Cmd.OpenIt ? Door.Open : Door.Locked);

        machine.Fire(Cmd.OpenIt);

        Assert.Equal(Door.Open, machine.State);
    }

    [Fact]
    public void CanFire_and_PermittedTriggers_respect_guards_and_ignores()
    {
        var machine = CreateDoor(hasKey: false);

        Assert.True(machine.CanFire(Cmd.OpenIt));
        Assert.False(machine.CanFire(Cmd.Lock));   // guard fails
        Assert.False(machine.CanFire(Cmd.CloseIt)); // ignored, no transition
        Assert.False(machine.CanFire(Cmd.Knock));   // unconfigured
        Assert.Equal([Cmd.OpenIt], machine.PermittedTriggers);
    }

    [Fact]
    public void Firing_from_an_entry_action_throws()
    {
        var machine = CreateDoor();
        machine.Configure(Door.Open).OnEntry(_ => machine.Fire(Cmd.CloseIt));

        Assert.Throws<InvalidOperationException>(() => machine.Fire(Cmd.OpenIt));
    }

    [Fact]
    public void Firing_from_a_guard_throws_and_leaves_state_unchanged()
    {
        StateMachine<Door, Cmd> machine = new(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIf(Cmd.OpenIt, Door.Open, () =>
            {
                machine.Fire(Cmd.Knock);
                return true;
            })
            .Permit(Cmd.Knock, Door.Locked);

        Assert.Throws<InvalidOperationException>(() => machine.Fire(Cmd.OpenIt));
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public void CanFire_from_a_guard_that_reentrantly_fires_throws_and_leaves_state_unchanged()
    {
        StateMachine<Door, Cmd> machine = new(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIf(Cmd.OpenIt, Door.Open, () =>
            {
                machine.Fire(Cmd.Knock);
                return true;
            })
            .Permit(Cmd.Knock, Door.Locked);

        // A stale rule snapshot from before the reentrant fire would otherwise let
        // CanFire answer against a machine that has already moved out from under it.
        Assert.Throws<InvalidOperationException>(() => machine.CanFire(Cmd.OpenIt));
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public void Firing_from_a_dynamic_destination_selector_throws()
    {
        StateMachine<Door, Cmd> machine = new(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitDynamic(Cmd.OpenIt, _ =>
            {
                machine.Fire(Cmd.Knock);
                return Door.Open;
            })
            .Permit(Cmd.Knock, Door.Locked);

        Assert.Throws<InvalidOperationException>(() => machine.Fire(Cmd.OpenIt));
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public void PermittedTriggers_from_an_entry_action_throws_even_when_the_new_state_has_no_rules()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed).Permit(Cmd.OpenIt, Door.Open);
        // Door.Open has an entry action but no rules — the query must still hit the
        // reentrancy guard instead of quietly answering [] mid-transition.
        machine.Configure(Door.Open).OnEntry(t => _ = machine.PermittedTriggers);

        Assert.Throws<InvalidOperationException>(() => machine.Fire(Cmd.OpenIt));
    }

    [Fact]
    public void Transitioned_handler_can_chain_a_follow_up_fire()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed).Permit(Cmd.OpenIt, Door.Open);
        machine.Configure(Door.Open).Permit(Cmd.CloseIt, Door.Closed);

        var raised = new List<Door>();
        machine.Transitioned += t =>
        {
            raised.Add(t.Destination);
            if (t.Destination == Door.Open)
                machine.Fire(Cmd.CloseIt);
        };

        var result = machine.Fire(Cmd.OpenIt);

        // The outer result describes the first transition; the chained one already ran.
        Assert.Equal(new Result.Transitioned(Door.Closed, Door.Open, Cmd.OpenIt), result);
        Assert.Equal(Door.Closed, machine.State);
        Assert.Equal([Door.Open, Door.Closed], raised);
    }

    [Fact]
    public void EnsureTransitioned_returns_the_case_or_throws()
    {
        var machine = CreateDoor();

        var transitioned = machine.Fire(Cmd.OpenIt).EnsureTransitioned();
        Assert.Equal(Door.Open, transitioned.Destination);

        var ex = Assert.Throws<InvalidOperationException>(() => machine.Fire(Cmd.Knock).EnsureTransitioned());
        Assert.Contains("Knock", ex.Message);
    }
}

public class RecordStateTests
{
    // States themselves can be a closed union — value equality makes the lookups work.
    private abstract record Conn
    {
        public sealed record Idle : Conn;
        public sealed record Connected(string Host) : Conn;
    }

    private enum Net { Connect, Drop }

    [Fact]
    public void Record_states_transition_by_value_equality()
    {
        var machine = new StateMachine<Conn, Net>(new Conn.Idle());
        machine.Configure(new Conn.Idle()).Permit(Net.Connect, new Conn.Connected("srv1"));
        machine.Configure(new Conn.Connected("srv1")).Permit(Net.Drop, new Conn.Idle());

        machine.Fire(Net.Connect);
        Assert.Equal(new Conn.Connected("srv1"), machine.State);

        var host = machine.State switch
        {
            Conn.Connected(var h) => h,
            _ => "none",
        };
        Assert.Equal("srv1", host);

        machine.Fire(Net.Drop);
        Assert.Equal(new Conn.Idle(), machine.State);
    }
}
