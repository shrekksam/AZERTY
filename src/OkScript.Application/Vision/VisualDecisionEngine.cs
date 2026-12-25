namespace OkScript.Application.Vision;

public enum VisualDecisionAction { NoMatch, PreviewOnly, WaitForStability, WaitForCooldown, StopAtActionLimit, Tap }

public sealed record VisualDecisionContext(
    bool HasMatch, bool TapAllowed, int StableDetections, int RequiredStableDetections,
    bool CooldownElapsed, int ActionsSent, int MaximumActions);

public sealed record VisualDecision(VisualDecisionAction Action, string Reason);

/// <summary>Pure rule evaluator. It never sends input; callers must execute Tap explicitly.</summary>
public static class VisualDecisionEngine
{
    public static VisualDecision Evaluate(VisualDecisionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.StableDetections < 0 || context.RequiredStableDetections < 1 ||
            context.ActionsSent < 0 || context.MaximumActions < 1)
            throw new ArgumentOutOfRangeException(nameof(context), "Decision context contains invalid counters or limits.");
        if (!context.HasMatch) return new(VisualDecisionAction.NoMatch, "No matching detection.");
        if (context.ActionsSent >= context.MaximumActions) return new(VisualDecisionAction.StopAtActionLimit, "Per-device action limit reached.");
        if (!context.TapAllowed) return new(VisualDecisionAction.PreviewOnly, "Tap is disabled; preview only.");
        if (context.StableDetections < context.RequiredStableDetections) return new(VisualDecisionAction.WaitForStability, "Detection has not been stable long enough.");
        if (!context.CooldownElapsed) return new(VisualDecisionAction.WaitForCooldown, "Tap cooldown has not elapsed.");
        return new(VisualDecisionAction.Tap, "All visual action conditions are satisfied.");
    }
}
