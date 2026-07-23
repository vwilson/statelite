namespace Statelite.Sample;

internal static class OrderedRulesSample
{
    public static void Run()
    {
        Evaluate("service paused", servicePaused: true, riskScore: 20);
        Evaluate("high risk", servicePaused: false, riskScore: 85);
        Evaluate("low risk", servicePaused: false, riskScore: 20);
    }

    private static void Evaluate(string scenario, bool servicePaused, int riskScore)
    {
        var review = new StateMachine<ReviewState, ReviewTrigger>(ReviewState.Pending);

        // The first passing rule wins. A guarded rule that does not pass falls
        // through to the next rule registered for the same trigger.
        review.Configure(ReviewState.Pending)
            .IgnoreIf(ReviewTrigger.Evaluate, () => servicePaused)
            .PermitIf(
                ReviewTrigger.Evaluate,
                ReviewState.ManualReview,
                () => riskScore >= 70)
            .Permit(ReviewTrigger.Evaluate, ReviewState.Approved);

        var result = review.Fire(ReviewTrigger.Evaluate);
        Console.WriteLine(
            $"{scenario,-14}: {result.GetType().Name,-12} (state: {review.State})");
    }
}

internal enum ReviewState
{
    Pending,
    ManualReview,
    Approved,
}

internal enum ReviewTrigger
{
    Evaluate,
}
