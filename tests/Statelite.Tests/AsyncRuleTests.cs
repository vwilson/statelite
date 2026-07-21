using Statelite;
using Result = Statelite.FireResult<Statelite.Tests.Door, Statelite.Tests.Cmd>;

namespace Statelite.Tests;

public class AsyncRuleTests
{
    [Fact]
    public async Task PermitIfAsync_transitions_when_the_awaited_guard_passes()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIfAsync(Cmd.OpenIt, Door.Open, async () => { await Task.Yield(); return true; });

        var result = await machine.FireAsync(Cmd.OpenIt);

        Assert.Equal(new Result.Transitioned(Door.Closed, Door.Open, Cmd.OpenIt), result);
        Assert.Equal(Door.Open, machine.State);
    }

    [Fact]
    public async Task PermitIfAsync_rejects_when_every_awaited_guard_fails()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIfAsync(Cmd.OpenIt, Door.Open, async () => { await Task.Yield(); return false; });

        Assert.Equal(new Result.Rejected(Door.Closed, Cmd.OpenIt), await machine.FireAsync(Cmd.OpenIt));
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public async Task Async_guards_evaluate_sequentially_and_the_first_passing_rule_wins()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        var evaluated = new List<string>();
        machine.Configure(Door.Closed)
            .PermitIfAsync(Cmd.OpenIt, Door.Locked, async () => { evaluated.Add("first"); await Task.Yield(); return false; })
            .PermitIfAsync(Cmd.OpenIt, Door.Open, async () => { evaluated.Add("second"); await Task.Yield(); return true; })
            .PermitIfAsync(Cmd.OpenIt, Door.Closed, async () => { evaluated.Add("third"); await Task.Yield(); return true; });

        await machine.FireAsync(Cmd.OpenIt);

        Assert.Equal(Door.Open, machine.State);
        Assert.Equal(["first", "second"], evaluated); // in order, and "third" was never evaluated
    }

    [Fact]
    public async Task Guarded_async_ignore_falls_through_to_a_permit()
    {
        var muted = true;
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .IgnoreIfAsync(Cmd.OpenIt, async () => { await Task.Yield(); return muted; })
            .Permit(Cmd.OpenIt, Door.Open);

        Assert.IsType<Result.Ignored>(await machine.FireAsync(Cmd.OpenIt));
        Assert.Equal(Door.Closed, machine.State);

        muted = false;
        Assert.IsType<Result.Transitioned>(await machine.FireAsync(Cmd.OpenIt));
        Assert.Equal(Door.Open, machine.State);
    }

    [Fact]
    public async Task PermitDynamicAsync_awaits_the_destination_selector()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitDynamicAsync(Cmd.OpenIt, async trigger =>
            {
                await Task.Yield();
                return trigger is Cmd.OpenIt ? Door.Open : Door.Locked;
            });

        await machine.FireAsync(Cmd.OpenIt);

        Assert.Equal(Door.Open, machine.State);
    }

    [Fact]
    public async Task Guarded_dynamic_async_rule_falls_through_when_its_guard_fails()
    {
        var redirect = false;
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitDynamicIfAsync(
                Cmd.OpenIt,
                async trigger => { await Task.Yield(); return trigger is Cmd.OpenIt ? Door.Locked : Door.Closed; },
                async () => { await Task.Yield(); return redirect; })
            .Permit(Cmd.OpenIt, Door.Open);

        await machine.FireAsync(Cmd.OpenIt);
        Assert.Equal(Door.Open, machine.State); // guard failed -> fell through to the Permit

        redirect = true;
        machine.Configure(Door.Open).Permit(Cmd.CloseIt, Door.Closed);
        await machine.FireAsync(Cmd.CloseIt);
        await machine.FireAsync(Cmd.OpenIt);
        Assert.Equal(Door.Locked, machine.State); // guard passed -> awaited selector chose Locked
    }

    [Fact]
    public async Task Cancellation_token_flows_to_async_guards_and_selectors()
    {
        using var cts = new CancellationTokenSource();
        var observed = new List<CancellationToken>();
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIfAsync(Cmd.OpenIt, Door.Locked, ct => { observed.Add(ct); return Task.FromResult(false); })
            .PermitDynamicAsync(Cmd.OpenIt, (_, ct) => { observed.Add(ct); return Task.FromResult(Door.Open); });

        await machine.FireAsync(Cmd.OpenIt, cts.Token);

        Assert.Equal(Door.Open, machine.State);
        Assert.Equal([cts.Token, cts.Token], observed);
    }

    [Fact]
    public void Fire_throws_when_resolution_reaches_an_async_rule()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIfAsync(Cmd.OpenIt, Door.Open, () => Task.FromResult(true));

        var ex = Assert.Throws<InvalidOperationException>(() => machine.Fire(Cmd.OpenIt));

        Assert.Contains("FireAsync", ex.Message);
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public void Fire_succeeds_when_an_earlier_sync_rule_wins_before_any_async_rule()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .PermitIfAsync(Cmd.OpenIt, Door.Locked, () => Task.FromResult(true)); // never reached

        Assert.True(machine.Fire(Cmd.OpenIt).Succeeded);
        Assert.Equal(Door.Open, machine.State);
    }

    [Fact]
    public void CanFire_and_PermittedTriggers_throw_when_they_reach_an_async_rule()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .Permit(Cmd.CloseIt, Door.Closed)
            .PermitIfAsync(Cmd.OpenIt, Door.Open, () => Task.FromResult(true));

        Assert.Throws<InvalidOperationException>(() => machine.CanFire(Cmd.OpenIt));
        Assert.Throws<InvalidOperationException>(() => { _ = machine.PermittedTriggers; });
        Assert.True(machine.CanFire(Cmd.CloseIt)); // sync-only triggers still answer
    }

    [Fact]
    public async Task CanFireAsync_and_GetPermittedTriggersAsync_evaluate_async_guards()
    {
        var hasKey = false;
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .PermitIfAsync(Cmd.Lock, Door.Locked, async () => { await Task.Yield(); return hasKey; })
            .Ignore(Cmd.CloseIt);

        Assert.False(await machine.CanFireAsync(Cmd.Lock));
        Assert.Equal([Cmd.OpenIt], await machine.GetPermittedTriggersAsync());

        hasKey = true;
        Assert.True(await machine.CanFireAsync(Cmd.Lock));
        Assert.Equal([Cmd.OpenIt, Cmd.Lock], await machine.GetPermittedTriggersAsync());
    }

    [Fact]
    public async Task CanFireAsync_from_a_guard_that_reentrantly_fires_throws_and_leaves_state_unchanged()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIfAsync(Cmd.OpenIt, Door.Open, async () =>
            {
                await machine.FireAsync(Cmd.Knock);
                return true;
            })
            .Permit(Cmd.Knock, Door.Locked);

        // Without the reentrancy guard, a stale rule snapshot captured before the
        // reentrant fire would let CanFireAsync answer against a machine that already
        // moved out from under it (the bug GetPermittedTriggersAsync would inherit too).
        await Assert.ThrowsAsync<InvalidOperationException>(() => machine.CanFireAsync(Cmd.OpenIt).AsTask());
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public async Task GetPermittedTriggersAsync_from_a_guard_that_reentrantly_fires_throws()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIfAsync(Cmd.OpenIt, Door.Open, async () =>
            {
                await machine.FireAsync(Cmd.Knock);
                return true;
            })
            .Permit(Cmd.Knock, Door.Locked);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => machine.GetPermittedTriggersAsync().AsTask());
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public async Task Reentrant_fire_from_an_async_guard_throws()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitIfAsync(Cmd.OpenIt, Door.Open, async () =>
            {
                await machine.FireAsync(Cmd.Knock);
                return true;
            })
            .Permit(Cmd.Knock, Door.Locked);

        await Assert.ThrowsAsync<InvalidOperationException>(() => machine.FireAsync(Cmd.OpenIt).AsTask());
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public async Task Reentrant_fire_from_an_async_destination_selector_throws()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .PermitDynamicAsync(Cmd.OpenIt, async _ =>
            {
                await machine.FireAsync(Cmd.Knock);
                return Door.Open;
            })
            .Permit(Cmd.Knock, Door.Locked);

        await Assert.ThrowsAsync<InvalidOperationException>(() => machine.FireAsync(Cmd.OpenIt).AsTask());
        Assert.Equal(Door.Closed, machine.State);
    }
}
