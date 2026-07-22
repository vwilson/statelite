using Statelite;
using Result = Statelite.FireResult<Statelite.Tests.Door, Statelite.Tests.Cmd>;

namespace Statelite.Tests;

public class AsyncActionTests
{
    [Fact]
    public async Task FireAsync_works_with_a_sync_only_configuration()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .Ignore(Cmd.CloseIt);

        Assert.Equal(new Result.Ignored(Door.Closed, Cmd.CloseIt), await machine.FireAsync(Cmd.CloseIt));
        Assert.Equal(new Result.Transitioned(Door.Closed, Door.Open, Cmd.OpenIt), await machine.FireAsync(Cmd.OpenIt));
        Assert.Equal(new Result.Rejected(Door.Open, Cmd.Knock), await machine.FireAsync(Cmd.Knock));
    }

    [Fact]
    public async Task Async_exit_then_entry_actions_run_in_order_before_the_event()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        var log = new List<string>();
        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .OnExitAsync(async t => { await Task.Yield(); log.Add($"exit {t.Source}->{t.Destination}"); });
        machine.Configure(Door.Open)
            .OnEntryAsync(async t => { await Task.Yield(); log.Add($"enter by {t.Trigger}"); });
        machine.Transitioned += t => log.Add($"event {t.Destination}");

        var result = await machine.FireAsync(Cmd.OpenIt);

        Assert.Equal(new Result.Transitioned(Door.Closed, Door.Open, Cmd.OpenIt), result);
        Assert.Equal(["exit Closed->Open", "enter by OpenIt", "event Open"], log);
    }

    [Fact]
    public async Task Mixed_sync_and_async_actions_run_in_registration_order()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        var log = new List<string>();
        machine.Configure(Door.Closed).Permit(Cmd.OpenIt, Door.Open);
        machine.Configure(Door.Open)
            .OnEntry(_ => log.Add("sync 1"))
            .OnEntryAsync(async _ => { await Task.Yield(); log.Add("async 2"); })
            .OnEntry(_ => log.Add("sync 3"))
            .OnEntryAsync(async _ => { await Task.Yield(); log.Add("async 4"); });

        await machine.FireAsync(Cmd.OpenIt);

        Assert.Equal(["sync 1", "async 2", "sync 3", "async 4"], log);
    }

    [Fact]
    public async Task Cancellation_token_flows_to_async_actions()
    {
        using var cts = new CancellationTokenSource();
        CancellationToken observed = default;
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed).Permit(Cmd.OpenIt, Door.Open);
        machine.Configure(Door.Open).OnEntryAsync((_, ct) => { observed = ct; return Task.CompletedTask; });

        await machine.FireAsync(Cmd.OpenIt, cts.Token);

        Assert.Equal(cts.Token, observed);
    }

    [Fact]
    public async Task Precancelled_token_throws_before_anything_runs()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        var log = new List<string>();
        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .OnExit(_ => log.Add("exit"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => machine.FireAsync(Cmd.OpenIt, new CancellationToken(canceled: true)).AsTask());

        Assert.Equal(Door.Closed, machine.State);
        Assert.Empty(log);
    }

    [Fact]
    public async Task Cancellation_during_an_exit_action_leaves_state_unchanged_and_machine_usable()
    {
        using var cts = new CancellationTokenSource();
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .Ignore(Cmd.Knock)
            .OnExitAsync(async (_, ct) =>
            {
                cts.Cancel();
                await Task.Delay(Timeout.Infinite, ct);
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => machine.FireAsync(Cmd.OpenIt, cts.Token).AsTask());

        Assert.Equal(Door.Closed, machine.State);
        // The reentrancy guard was released, so the machine still answers.
        Assert.Equal(new Result.Ignored(Door.Closed, Cmd.Knock), machine.Fire(Cmd.Knock));
    }

    [Fact]
    public async Task FireAsync_from_an_async_entry_action_throws()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed).Permit(Cmd.OpenIt, Door.Open);
        machine.Configure(Door.Open)
            .Permit(Cmd.CloseIt, Door.Closed)
            .OnEntryAsync(async _ => await machine.FireAsync(Cmd.CloseIt));

        await Assert.ThrowsAsync<InvalidOperationException>(() => machine.FireAsync(Cmd.OpenIt).AsTask());
    }

    [Fact]
    public async Task Sync_Fire_from_an_async_entry_action_throws()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed).Permit(Cmd.OpenIt, Door.Open);
        machine.Configure(Door.Open)
            .Permit(Cmd.CloseIt, Door.Closed)
            .OnEntryAsync(_ =>
            {
                machine.Fire(Cmd.CloseIt);
                return Task.CompletedTask;
            });

        await Assert.ThrowsAsync<InvalidOperationException>(() => machine.FireAsync(Cmd.OpenIt).AsTask());
    }

    [Fact]
    public async Task GetPermittedTriggersAsync_from_an_async_entry_action_throws_even_when_the_new_state_has_no_rules()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed).Permit(Cmd.OpenIt, Door.Open);
        // Door.Open has an entry action but no rules — the query must still hit the
        // reentrancy guard instead of quietly answering [] mid-transition.
        machine.Configure(Door.Open).OnEntryAsync(async _ => await machine.GetPermittedTriggersAsync());

        await Assert.ThrowsAsync<InvalidOperationException>(() => machine.FireAsync(Cmd.OpenIt).AsTask());
    }

    [Fact]
    public async Task Overlapping_fire_while_FireAsync_is_pending_throws()
    {
        var gate = new TaskCompletionSource();
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .Ignore(Cmd.Knock);
        machine.Configure(Door.Open).OnEntryAsync(_ => gate.Task);

        var pending = machine.FireAsync(Cmd.OpenIt);

        Assert.Throws<InvalidOperationException>(() => machine.Fire(Cmd.Knock));

        gate.SetResult();
        Assert.True((await pending).Succeeded);
        Assert.Equal(Door.Open, machine.State);
    }

    [Fact]
    public void Fire_throws_when_the_destination_has_async_entry_actions_and_nothing_runs()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        var log = new List<string>();
        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .OnExit(_ => log.Add("exit"));
        machine.Configure(Door.Open).OnEntryAsync(_ => Task.CompletedTask);

        var ex = Assert.Throws<InvalidOperationException>(() => machine.Fire(Cmd.OpenIt));

        Assert.Contains("FireAsync", ex.Message);
        Assert.Equal(Door.Closed, machine.State);
        Assert.Empty(log); // fail fast: not even the sync exit action ran
    }

    [Fact]
    public void Fire_throws_when_the_source_has_async_exit_actions()
    {
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .Permit(Cmd.OpenIt, Door.Open)
            .OnExitAsync(_ => Task.CompletedTask);

        Assert.Throws<InvalidOperationException>(() => machine.Fire(Cmd.OpenIt));
        Assert.Equal(Door.Closed, machine.State);
    }

    [Fact]
    public void Fire_still_ignores_and_rejects_on_states_with_async_actions()
    {
        // Ignored/Rejected run no actions, so the sync path still answers them.
        var machine = new StateMachine<Door, Cmd>(Door.Closed);
        machine.Configure(Door.Closed)
            .Ignore(Cmd.CloseIt)
            .OnEntryAsync(_ => Task.CompletedTask)
            .OnExitAsync(_ => Task.CompletedTask);

        Assert.Equal(new Result.Ignored(Door.Closed, Cmd.CloseIt), machine.Fire(Cmd.CloseIt));
        Assert.Equal(new Result.Rejected(Door.Closed, Cmd.Knock), machine.Fire(Cmd.Knock));
    }
}
