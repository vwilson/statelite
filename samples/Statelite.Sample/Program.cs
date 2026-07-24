using Statelite.Sample;

var samples = new Dictionary<string, Func<Task>>(StringComparer.OrdinalIgnoreCase)
{
    ["basic"] = () =>
    {
        BasicSample.Run();
        return Task.CompletedTask;
    },
    ["rules"] = () =>
    {
        OrderedRulesSample.Run();
        return Task.CompletedTask;
    },
    ["async"] = AsyncSample.RunAsync,
};

IEnumerable<string> requestedSamples = args.Length == 0 ? samples.Keys : args;

foreach (var name in requestedSamples)
{
    if (!samples.TryGetValue(name, out var run))
    {
        Console.Error.WriteLine(
            $"Unknown sample '{name}'. Choose from: {string.Join(", ", samples.Keys)}.");
        Environment.ExitCode = 1;
        return;
    }

    Console.WriteLine($"--- {name} ---");
    await run();
    Console.WriteLine();
}
