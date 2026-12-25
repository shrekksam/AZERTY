using System.Globalization;
using OkScript.Application.Vision;
using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Conditions;

/// <summary>
/// Evaluates a YOLO detection observation (never triggers an action). By default the
/// observation is read from the per-context variable "vision_result"; a provider can be
/// supplied to fetch a fresh observation elsewhere.
/// </summary>
public sealed class YoloConditionEvaluator : IConditionEvaluator
{
    public const string DefaultObservationVariable = "vision_result";
    public const double DefaultThreshold = 0.5;

    private readonly Func<WorkflowExecutionContext, CancellationToken, Task<VisionAnalysisResult?>>? _provider;

    public YoloConditionEvaluator(Func<WorkflowExecutionContext, CancellationToken, Task<VisionAnalysisResult?>>? provider = null)
        => _provider = provider;

    public string EvaluatorType => "yolo";

    public async Task<ConditionResult> EvaluateAsync(
        ConditionDefinition condition,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(context);
        ConditionOperandResolver.ThrowIfCancelled(context, cancellationToken);

        var threshold = condition.Threshold ?? DefaultThreshold;
        if (!double.IsFinite(threshold) || threshold is < 0 or > 1)
            throw new ConditionEvaluationException("INVALID_CONDITION", $"Seuil de confiance YOLO invalide : {threshold}.");

        var observation = await GetObservationAsync(context, cancellationToken).ConfigureAwait(false);
        if (observation is null)
            return new ConditionResult(false, EvaluatorType, null, "Aucune observation vision disponible.");

        var target = condition.TargetClass?.Trim();
        var best = observation.Detections
            .Where(d => double.IsFinite(d.Confidence) && d.Confidence >= threshold &&
                        (string.IsNullOrEmpty(target) || d.Label.Equals(target, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(d => d.Confidence)
            .FirstOrDefault();

        if (best is null)
        {
            var message = string.IsNullOrEmpty(target)
                ? $"Aucune detection avec confiance >= {threshold.ToString("0.###", CultureInfo.InvariantCulture)}."
                : $"Aucune detection '{target}' avec confiance >= {threshold.ToString("0.###", CultureInfo.InvariantCulture)}.";
            return new ConditionResult(false, EvaluatorType, null, message);
        }

        var actual = best.Confidence.ToString("0.####", CultureInfo.InvariantCulture);
        return new ConditionResult(true, EvaluatorType, actual,
            $"Detection '{best.Label}' confiance {actual} >= {threshold.ToString("0.###", CultureInfo.InvariantCulture)}.");
    }

    internal async Task<VisionAnalysisResult?> GetObservationAsync(WorkflowExecutionContext context, CancellationToken cancellationToken)
    {
        if (_provider is not null)
            return await _provider(context, cancellationToken).ConfigureAwait(false);
        if (!context.Variables.TryGetValue(DefaultObservationVariable, out var value))
            return null;
        return value switch
        {
            null => null,
            VisionAnalysisResult result => result,
            _ => throw new ConditionEvaluationException("TYPE_INCOMPATIBLE",
                $"La variable '{DefaultObservationVariable}' n'est pas une VisionAnalysisResult.")
        };
    }
}
