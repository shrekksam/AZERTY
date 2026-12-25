using OkScript.Application.Vision;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class VisualDecisionEngineTests
{
    [Fact] public void MissingDetectionNeverTaps() => Assert.Equal(VisualDecisionAction.NoMatch,
        VisualDecisionEngine.Evaluate(new(false, true, 10, 2, true, 0, 5)).Action);

    [Fact] public void PreviewModeNeverTaps() => Assert.Equal(VisualDecisionAction.PreviewOnly,
        VisualDecisionEngine.Evaluate(new(true, false, 10, 2, true, 0, 5)).Action);

    [Fact] public void RequiresStableDetection() => Assert.Equal(VisualDecisionAction.WaitForStability,
        VisualDecisionEngine.Evaluate(new(true, true, 1, 2, true, 0, 5)).Action);

    [Fact] public void EnforcesCooldown() => Assert.Equal(VisualDecisionAction.WaitForCooldown,
        VisualDecisionEngine.Evaluate(new(true, true, 2, 2, false, 0, 5)).Action);

    [Fact] public void EnforcesActionLimitBeforeTap() => Assert.Equal(VisualDecisionAction.StopAtActionLimit,
        VisualDecisionEngine.Evaluate(new(true, true, 2, 2, true, 5, 5)).Action);

    [Fact] public void TapsOnlyWhenEveryConditionIsSatisfied() => Assert.Equal(VisualDecisionAction.Tap,
        VisualDecisionEngine.Evaluate(new(true, true, 2, 2, true, 1, 5)).Action);

    [Fact] public void RejectsInvalidCounters() => Assert.Throws<ArgumentOutOfRangeException>(() =>
        VisualDecisionEngine.Evaluate(new(true, true, -1, 2, true, 0, 5)));
}
