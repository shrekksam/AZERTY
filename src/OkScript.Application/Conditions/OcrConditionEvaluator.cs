using System.Globalization;
using OkScript.Application.Vision;
using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Conditions;

/// <summary>Evaluates OCR text from a vision observation; text matching is case-insensitive.</summary>
public sealed class OcrConditionEvaluator : IConditionEvaluator
{
    private readonly Func<WorkflowExecutionContext, CancellationToken, Task<VisionAnalysisResult?>>? _provider;

    public OcrConditionEvaluator(Func<WorkflowExecutionContext, CancellationToken, Task<VisionAnalysisResult?>>? provider = null)
        => _provider = provider;

    public string EvaluatorType => "ocr";

    public async Task<ConditionResult> EvaluateAsync(
        ConditionDefinition condition,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(context);
        ConditionOperandResolver.ThrowIfCancelled(context, cancellationToken);

        if (!Enum.IsDefined(condition.Operator))
            throw new ConditionEvaluationException("UNKNOWN_OPERATOR", $"Operateur OCR inconnu : {(int)condition.Operator}.");

        var expected = condition.ExpectedText ?? condition.Right?.Literal;
        if (expected is null)
            throw new ConditionEvaluationException("INVALID_CONDITION", "ExpectedText est obligatoire pour une condition OCR.");

        var observation = await GetObservationAsync(context, cancellationToken).ConfigureAwait(false);
        if (observation is null)
            return new ConditionResult(false, EvaluatorType, null, "Aucune observation vision disponible.");

        var text = observation.OcrText ?? string.Empty;
        bool satisfied;
        switch (condition.Operator)
        {
            case ConditionOperator.Equals:
                satisfied = string.Equals(text.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);
                break;
            case ConditionOperator.NotEquals:
                satisfied = !string.Equals(text.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);
                break;
            case ConditionOperator.Contains:
                satisfied = text.Contains(expected, StringComparison.OrdinalIgnoreCase);
                break;
            case ConditionOperator.StartsWith:
                satisfied = text.StartsWith(expected, StringComparison.OrdinalIgnoreCase);
                break;
            case ConditionOperator.EndsWith:
                satisfied = text.EndsWith(expected, StringComparison.OrdinalIgnoreCase);
                break;
            default:
                throw new ConditionEvaluationException("UNKNOWN_OPERATOR", $"Operateur non supporte pour OCR : {condition.Operator}.");
        }

        var message = text.Length == 0
            ? $"Texte OCR vide ; recherche de '{expected}' : {(satisfied ? "vraie" : "fausse")}."
            : $"OCR '{condition.Operator}' sur '{expected}' : {(satisfied ? "present" : "absent")}.";
        return new ConditionResult(satisfied, EvaluatorType, text, message);
    }

    private async Task<VisionAnalysisResult?> GetObservationAsync(WorkflowExecutionContext context, CancellationToken cancellationToken)
    {
        if (_provider is not null)
            return await _provider(context, cancellationToken).ConfigureAwait(false);
        if (!context.Variables.TryGetValue(YoloConditionEvaluator.DefaultObservationVariable, out var value))
            return null;
        return value switch
        {
            null => null,
            VisionAnalysisResult result => result,
            _ => throw new ConditionEvaluationException("TYPE_INCOMPATIBLE",
                $"La variable '{YoloConditionEvaluator.DefaultObservationVariable}' n'est pas une VisionAnalysisResult.")
        };
    }
}
