namespace Statelite.Sample;

internal static class AsyncSample
{
    public static async Task RunAsync()
    {
        var releaseApproved = false;
        var persistedStates = new List<DeploymentState>();
        var deployment =
            new StateMachine<DeploymentState, DeploymentTrigger>(DeploymentState.Ready);

        deployment.Configure(DeploymentState.Ready)
            .PermitIfAsync(
                DeploymentTrigger.Deploy,
                DeploymentState.Deployed,
                async cancellationToken =>
                {
                    await Task.Delay(25, cancellationToken);
                    return releaseApproved;
                });

        deployment.Configure(DeploymentState.Deployed)
            .OnEntryAsync(async (transition, cancellationToken) =>
            {
                await Task.Delay(25, cancellationToken);
                persistedStates.Add(transition.Destination);
                Console.WriteLine($"persisted: {transition.Destination}");
            });

        // Transitioned runs after all awaited entry actions have completed.
        deployment.Transitioned += transition =>
            Console.WriteLine($"event: {transition.Source} -> {transition.Destination}");

        var rejected = await deployment.FireAsync(DeploymentTrigger.Deploy);
        Console.WriteLine($"before approval: {rejected.GetType().Name}");

        releaseApproved = true;
        var permitted = await deployment.GetPermittedTriggersAsync();
        Console.WriteLine($"permitted now: [{string.Join(", ", permitted)}]");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var completed =
            await deployment.FireAsync(DeploymentTrigger.Deploy, timeout.Token);

        Console.WriteLine(
            $"after approval: {completed.GetType().Name}, " +
            $"saved {persistedStates.Count} state");
    }
}

internal enum DeploymentState
{
    Ready,
    Deployed,
}

internal enum DeploymentTrigger
{
    Deploy,
}
