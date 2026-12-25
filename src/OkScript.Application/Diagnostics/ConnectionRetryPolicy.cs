namespace OkScript.Application.Diagnostics;

/// <summary>Deterministic bounded exponential backoff; caller owns cancellation and actual reconnect attempts.</summary>
public sealed record ConnectionRetryPolicy(int MaxAttempts = 5, TimeSpan? InitialDelay = null, TimeSpan? MaxDelay = null)
{
    public TimeSpan GetDelay(int failedAttempt)
    {
        if (MaxAttempts < 1) throw new InvalidOperationException("MaxAttempts must be at least one.");
        if (failedAttempt < 1 || failedAttempt > MaxAttempts) throw new ArgumentOutOfRangeException(nameof(failedAttempt));
        var initial = InitialDelay ?? TimeSpan.FromSeconds(1);
        var maximum = MaxDelay ?? TimeSpan.FromSeconds(15);
        if (initial < TimeSpan.Zero || maximum < initial) throw new InvalidOperationException("Invalid retry delay bounds.");
        var factor = Math.Pow(2, failedAttempt - 1);
        return TimeSpan.FromMilliseconds(Math.Min(maximum.TotalMilliseconds, initial.TotalMilliseconds * factor));
    }
}
