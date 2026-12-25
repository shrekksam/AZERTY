namespace OkScript.Infrastructure.Python;

public sealed record PythonRestartDecision(bool ShouldRestart, TimeSpan Delay, int NextAttempt, string Reason)
{
    public static PythonRestartDecision No(string reason) => new(false, TimeSpan.Zero, 0, reason);
}

/// <summary>
/// Bounded Python restart policy: no restart after a clean exit, capped exponential backoff,
/// a maximum number of restarts and crash-loop detection for short-lived processes.
/// </summary>
public sealed class PythonRestartPolicy
{
    public PythonRestartPolicy(
        int maxRestarts = 3,
        TimeSpan? initialDelay = null,
        TimeSpan? maxDelay = null,
        double backoffFactor = 2.0,
        TimeSpan? crashLoopThreshold = null,
        int maxFastCrashes = 2)
    {
        if (maxRestarts < 0) throw new ArgumentOutOfRangeException(nameof(maxRestarts));
        var initial = initialDelay ?? TimeSpan.FromMilliseconds(500);
        var max = maxDelay ?? TimeSpan.FromSeconds(30);
        if (initial <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(initialDelay));
        if (max < initial) throw new ArgumentOutOfRangeException(nameof(maxDelay));
        if (double.IsNaN(backoffFactor) || double.IsInfinity(backoffFactor) || backoffFactor < 1.0)
            throw new ArgumentOutOfRangeException(nameof(backoffFactor));
        var threshold = crashLoopThreshold ?? TimeSpan.FromSeconds(5);
        if (threshold < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(crashLoopThreshold));
        if (maxFastCrashes < 0) throw new ArgumentOutOfRangeException(nameof(maxFastCrashes));

        MaxRestarts = maxRestarts;
        InitialDelay = initial;
        MaxDelay = max;
        BackoffFactor = backoffFactor;
        CrashLoopThreshold = threshold;
        MaxFastCrashes = maxFastCrashes;
    }

    public int MaxRestarts { get; }
    public TimeSpan InitialDelay { get; }
    public TimeSpan MaxDelay { get; }
    public double BackoffFactor { get; }
    public TimeSpan CrashLoopThreshold { get; }
    public int MaxFastCrashes { get; }

    /// <summary>Decides what to do after an exit; <paramref name="restartCount"/> is the number already performed.</summary>
    public PythonRestartDecision Decide(int restartCount, int? exitCode, TimeSpan uptime)
    {
        if (restartCount < 0) throw new ArgumentOutOfRangeException(nameof(restartCount));
        if (exitCode == 0)
            return PythonRestartDecision.No("arret normal du processus Python");
        if (restartCount >= MaxRestarts)
            return PythonRestartDecision.No($"limite de {MaxRestarts} redemarrage(s) atteinte");
        if (uptime < CrashLoopThreshold && restartCount >= MaxFastCrashes)
            return PythonRestartDecision.No("crash loop detecte : processus Python instable");

        var factor = Math.Pow(BackoffFactor, Math.Min(restartCount, 30));
        var milliseconds = Math.Min(InitialDelay.TotalMilliseconds * factor, MaxDelay.TotalMilliseconds);
        var attempt = restartCount + 1;
        return new PythonRestartDecision(
            true,
            TimeSpan.FromMilliseconds(milliseconds),
            attempt,
            $"redemarrage {attempt}/{MaxRestarts} apres code de sortie {exitCode?.ToString() ?? "inconnu"}");
    }
}
