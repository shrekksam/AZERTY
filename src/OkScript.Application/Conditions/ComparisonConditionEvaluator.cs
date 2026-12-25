using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Conditions;

/// <summary>
/// Typed comparison of two operands. Numeric operands (including invariant numeric strings)
/// are compared as decimals; text comparisons use an explicit, fixed case-insensitive policy.
/// </summary>
public sealed class ComparisonConditionEvaluator : IConditionEvaluator
{
    public const StringComparison TextComparison = StringComparison.OrdinalIgnoreCase;

    public string EvaluatorType => "comparison";

    public Task<ConditionResult> EvaluateAsync(
        ConditionDefinition condition,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(context);
        ConditionOperandResolver.ThrowIfCancelled(context, cancellationToken);

        if (!Enum.IsDefined(condition.Operator))
            throw new ConditionEvaluationException("UNKNOWN_OPERATOR", $"Operateur de comparaison inconnu : {(int)condition.Operator}.");

        var left = ConditionOperandResolver.Resolve(condition.Left, context, "gauche");
        var right = ConditionOperandResolver.Resolve(condition.Right, context, "droite");
        var actual = ConditionOperandResolver.ToInvariantString(left);
        var leftIsNumber = ConditionOperandResolver.TryGetDecimal(left, out var leftNumber);
        var rightIsNumber = ConditionOperandResolver.TryGetDecimal(right, out var rightNumber);

        bool satisfied;
        switch (condition.Operator)
        {
            case ConditionOperator.Equals:
            case ConditionOperator.NotEquals:
            {
                bool equal;
                if (leftIsNumber && rightIsNumber)
                    equal = leftNumber == rightNumber;
                else if (left is null || right is null)
                    equal = left is null && right is null;
                else
                    equal = string.Equals(actual ?? string.Empty, ConditionOperandResolver.ToInvariantString(right) ?? string.Empty, TextComparison);
                satisfied = condition.Operator == ConditionOperator.Equals ? equal : !equal;
                break;
            }
            case ConditionOperator.GreaterThan:
            case ConditionOperator.GreaterOrEqual:
            case ConditionOperator.LessThan:
            case ConditionOperator.LessOrEqual:
            {
                if (!leftIsNumber || !rightIsNumber)
                    throw new ConditionEvaluationException("TYPE_INCOMPATIBLE",
                        $"Comparaison numerique impossible : gauche='{actual ?? "<absent>"}', droite='{ConditionOperandResolver.ToInvariantString(right) ?? "<absent>"}'.");
                satisfied = condition.Operator switch
                {
                    ConditionOperator.GreaterThan => leftNumber > rightNumber,
                    ConditionOperator.GreaterOrEqual => leftNumber >= rightNumber,
                    ConditionOperator.LessThan => leftNumber < rightNumber,
                    _ => leftNumber <= rightNumber
                };
                break;
            }
            case ConditionOperator.Contains:
            case ConditionOperator.StartsWith:
            case ConditionOperator.EndsWith:
            {
                var leftText = ConditionOperandResolver.ToInvariantString(left);
                var rightText = ConditionOperandResolver.ToInvariantString(right);
                if (leftText is null || rightText is null)
                    throw new ConditionEvaluationException("TYPE_INCOMPATIBLE", "Comparaison textuelle impossible : valeur absente.");
                satisfied = condition.Operator switch
                {
                    ConditionOperator.Contains => leftText.Contains(rightText, TextComparison),
                    ConditionOperator.StartsWith => leftText.StartsWith(rightText, TextComparison),
                    _ => leftText.EndsWith(rightText, TextComparison)
                };
                break;
            }
            default:
                throw new ConditionEvaluationException("UNKNOWN_OPERATOR", $"Operateur de comparaison inconnu : {condition.Operator}.");
        }

        return Task.FromResult(new ConditionResult(
            satisfied, EvaluatorType, actual,
            $"Comparaison '{condition.Operator}' : {(satisfied ? "vraie" : "fausse")}."));
    }
}
